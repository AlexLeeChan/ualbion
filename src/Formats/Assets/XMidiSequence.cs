using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace UAlbion.Formats.Assets;

public enum XMidiEventType { NoteOff, NoteOn, Controller, Program, PitchBend }

/// <param name="Time">In 1/120 s from the start</param>
/// <param name="A">Key, number of the controller, program or bend (0..16383, 8192 = none)</param>
/// <param name="B">Velocity or value of the controller</param>
public readonly record struct XMidiEvent(int Time, XMidiEventType Type, int Channel, int A, int B);

/// <summary>
/// The events of a song in the XMIDI format, in the order of time. Loops inside of a song are written out.
/// </summary>
public class XMidiSequence
{
    public const int TicksPerSecond = 120;
    const int MaxEvents = 1_000_000;
    const int ForLoop = 116; // Controllers with a meaning of their own in this format
    const int NextLoop = 117;

    public IReadOnlyList<XMidiEvent> Events { get; }

    /// <summary>When it is over or begins again</summary>
    public int Length { get; }

    XMidiSequence(List<XMidiEvent> events, int length)
    {
        Events = events;
        Length = length;
    }

    public static XMidiSequence Load(ReadOnlySpan<byte> data)
    {
        int start = FindChunk(data, "EVNT"u8, out int size);
        if (start < 0)
            throw new InvalidDataException("There is no song in this file");

        var events = new List<XMidiEvent>();
        var loops = new Stack<(int Position, int Left)>();
        var song = data.Slice(start, Math.Min(size, data.Length - start));
        int time = 0;
        int i = 0;
        while (i < song.Length && events.Count < MaxEvents)
        {
            while (i < song.Length && song[i] < 0x80) // Everything below is a pause
                time += song[i++];

            if (i >= song.Length)
                break;

            int status = song[i++];
            int channel = status & 0xf;
            switch (status >> 4)
            {
                case 0x9:
                    int key = song[i++];
                    int velocity = song[i++];
                    int duration = ReadLength(song, ref i);
                    events.Add(new XMidiEvent(time, XMidiEventType.NoteOn, channel, key, velocity));
                    events.Add(new XMidiEvent(time + duration, XMidiEventType.NoteOff, channel, key, 0));
                    break;

                case 0x8: case 0xa: i += 2; break;
                case 0xb:
                    int controller = song[i++];
                    int value = song[i++];
                    if (controller == ForLoop)
                    {
                        loops.Push((i, value));
                    }
                    else if (controller == NextLoop)
                    {
                        // Values below 64 leave the loop. Zero as number of rounds means that the song never comes any further
                        if (value < 64 || loops.Count == 0)
                        {
                            loops.TryPop(out _);
                        }
                        else
                        {
                            var (position, left) = loops.Pop();
                            if (left == 0)
                                return Build(events, time);

                            if (left > 1)
                            {
                                loops.Push((position, left - 1));
                                i = position;
                            }
                        }
                    }
                    else events.Add(new XMidiEvent(time, XMidiEventType.Controller, channel, controller, value));
                    break;

                case 0xc: events.Add(new XMidiEvent(time, XMidiEventType.Program, channel, song[i++], 0)); break;
                case 0xd: i++; break;
                case 0xe: events.Add(new XMidiEvent(time, XMidiEventType.PitchBend, channel, song[i] | song[i + 1] << 7, 0)); i += 2; break;
                case 0xf:
                    if (status == 0xff)
                    {
                        int type = song[i++];
                        int length = ReadLength(song, ref i);
                        i += length;
                        if (type == 0x2f) // The end
                            return Build(events, time);
                    }
                    else i += ReadLength(song, ref i);
                    break;
            }
        }

        return Build(events, time);
    }

    /// <summary>
    /// The song as an ordinary MIDI file. Its marks make a player go back to the beginning exactly at the end, without the pause
    /// that some add there.
    /// </summary>
    public byte[] ToMidi(Func<int, int> getVelocity = null)
    {
        const int ticksPerQuarter = 60; // Two quarters per second
        const int microsecondsPerQuarter = 500_000;

        var track = new MemoryStream();
        int time = 0;
        void Write(int at, ReadOnlySpan<byte> bytes)
        {
            WriteLength(track, at - time);
            time = at;
            track.Write(bytes);
        }

        void WriteMark(int at, string text)
        {
            Write(at, [0xff, 6, (byte)text.Length]);
            foreach (char c in text) track.WriteByte((byte)c);
        }

        Write(0, [0xff, 0x51, 3, microsecondsPerQuarter >> 16, microsecondsPerQuarter >> 8 & 0xff, microsecondsPerQuarter & 0xff]);
        WriteMark(0, "loopStart");
        foreach (var e in Events)
        {
            int at = Math.Min(e.Time, Length); // Whatever still sounds ends with the song
            byte channel = (byte)e.Channel;
            switch (e.Type)
            {
                case XMidiEventType.NoteOn: Write(at, [(byte)(0x90 | channel), (byte)e.A, (byte)(getVelocity == null || e.B == 0 ? e.B : getVelocity(e.B))]); break;
                case XMidiEventType.NoteOff: Write(at, [(byte)(0x80 | channel), (byte)e.A, 0]); break;
                case XMidiEventType.Controller: Write(at, [(byte)(0xb0 | channel), (byte)e.A, (byte)e.B]); break;
                case XMidiEventType.Program: Write(at, [(byte)(0xc0 | channel), (byte)e.A]); break;
                case XMidiEventType.PitchBend: Write(at, [(byte)(0xe0 | channel), (byte)(e.A & 0x7f), (byte)(e.A >> 7)]); break;
            }
        }

        WriteMark(Length, "loopEnd");
        Write(Length, [0xff, 0x2f, 0]);

        var result = new MemoryStream();
        result.Write("MThd"u8);
        result.Write([0, 0, 0, 6, 0, 0, 0, 1, 0, ticksPerQuarter]);
        result.Write("MTrk"u8);
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, (int)track.Length);
        result.Write(size);
        track.WriteTo(result);
        return result.ToArray();
    }

    static void WriteLength(MemoryStream stream, int value)
    {
        for (int shift = 21; shift > 0; shift -= 7)
            if (value >> shift != 0)
                stream.WriteByte((byte)(value >> shift & 0x7f | 0x80));
        stream.WriteByte((byte)(value & 0x7f));
    }

    static XMidiSequence Build(List<XMidiEvent> events, int time)
    {
        // Notes that end and begin at the same time do so in this order, everything else stays as it was
        var order = new int[events.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            int result = events[a].Time.CompareTo(events[b].Time);
            if (result == 0) result = (events[a].Type != XMidiEventType.NoteOff).CompareTo(events[b].Type != XMidiEventType.NoteOff);
            return result == 0 ? a.CompareTo(b) : result;
        });

        var sorted = new List<XMidiEvent>(events.Count);
        foreach (int i in order) sorted.Add(events[i]);
        return new XMidiSequence(sorted, time);
    }

    static int ReadLength(ReadOnlySpan<byte> data, ref int i)
    {
        int result = 0;
        while (true)
        {
            byte b = data[i++];
            result = result << 7 | b & 0x7f;
            if (b < 0x80)
                return result;
        }
    }

    static int FindChunk(ReadOnlySpan<byte> data, ReadOnlySpan<byte> name, out int size)
    {
        size = 0;
        int offset = data.IndexOf(name); // The groups around it have no meaning for a file with one song
        if (offset < 0 || offset + 8 > data.Length)
            return -1;

        size = (int)BinaryPrimitives.ReadUInt32BigEndian(data[(offset + 4)..]);
        return offset + 8;
    }
}
