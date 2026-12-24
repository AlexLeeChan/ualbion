using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Game.Audio;
using Xunit;

namespace UAlbion.Game.Tests;

public class AmbientSongTests
{
    static byte[] Song(params byte[] events)
    {
        var s = new MemoryStream();
        s.Write("FORM\0\0\0\0XMIDTIMB\0\0\0\0EVNT"u8);
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, events.Length);
        s.Write(size);
        s.Write(events);
        return s.ToArray();
    }

    [Fact]
    public void SequenceTest()
    {
        var song = XMidiSequence.Load(Song(
            0xc1, 120, 0xb1, 7, 96,
            0x91, 60, 100, 0x81, 0x00, // 128 long
            0x7f, 0x01, // A pause of 127 + 1
            0x91, 62, 90, 5,
            10, 0xe1, 0, 64,
            0xff, 0x2f, 0));

        Assert.Equal(138, song.Length);
        Assert.Equal(
        [
            new XMidiEvent(0, XMidiEventType.Program, 1, 120, 0),
            new XMidiEvent(0, XMidiEventType.Controller, 1, 7, 96),
            new XMidiEvent(0, XMidiEventType.NoteOn, 1, 60, 100),
            new XMidiEvent(128, XMidiEventType.NoteOff, 1, 60, 0), // Before the note that begins at the same time
            new XMidiEvent(128, XMidiEventType.NoteOn, 1, 62, 90),
            new XMidiEvent(133, XMidiEventType.NoteOff, 1, 62, 0),
            new XMidiEvent(138, XMidiEventType.PitchBend, 1, 8192, 0)
        ], song.Events);
    }

    [Fact]
    public void LoopTest()
    {
        var song = XMidiSequence.Load(Song(
            0xb0, 116, 3, // Three times
            0x90, 60, 100, 1, 10,
            0xb0, 117, 127,
            0x90, 61, 100, 1,
            0xff, 0x2f, 0));

        Assert.Equal([(0, 60), (10, 60), (20, 60), (30, 61)], song.Events.Where(x => x.Type == XMidiEventType.NoteOn).Select(x => (x.Time, x.A)));
        Assert.Throws<InvalidDataException>(() => XMidiSequence.Load(new byte[100]));
    }

    [Fact]
    public void MidiFileTest()
    {
        var midi = XMidiSequence.Load(Song(0xc9, 5, 0x99, 60, 100, 0x81, 0x00, 0x7f, 0x7f, 0xe1, 0, 64, 0xff, 0x2f, 0)).ToMidi();
        Assert.Equal(
        [
            .. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 0, 60,
            .. "MTrk"u8, 0, 0, 0, 51,
            0, 0xff, 0x51, 3, 0x07, 0xa1, 0x20,
            0, 0xff, 6, 9, .. "loopStart"u8,
            0, 0xc9, 5,
            0, 0x99, 60, 100,
            0x81, 0x00, 0x89, 60, 0,
            126, 0xe1, 0, 64,
            0, 0xff, 6, 7, .. "loopEnd"u8,
            0, 0xff, 0x2f, 0
        ], midi);
    }

    sealed class Sound(ISample sample, SoundSettings settings) : ISoundChannel
    {
        public ISample Sample => sample;
        public SoundSettings Settings { get; private set; } = settings;
        public bool IsPlaying { get; set; } = true;
        public void Change(SoundSettings x) => Settings = x;
        public void Stop() => IsPlaying = false;
    }

    static WaveLib Waves(params (int Instrument, int Root)[] waves)
    {
        var result = new WaveLib();
        for (int i = 0; i < result.Samples.Length; i++)
            result.Samples[i] = i < waves.Length
                ? new WaveLibSample { Active = true, Instrument = waves[i].Instrument, Type = waves[i].Root, Samples = new byte[10] }
                : new WaveLibSample();
        return result;
    }

    [Fact]
    public void PlayerTest()
    {
        var song = XMidiSequence.Load(Song(
            0xc1, 120, 0xb1, 7, 100, 0xb1, 10, 32,
            0x91, 72, 127, 60, // An octave above the recording
            60, 0xb1, 7, 50,
            60, 0xff, 0x2f, 0));
        var sounds = new List<Sound>();
        var waves = Waves((120, 60), (121, 60));
        var player = new AmbientSongPlayer(song, waves, (sample, settings) =>
        {
            sounds.Add(new Sound(sample, settings));
            return sounds[^1];
        });

        player.Advance(0);
        var sound = Assert.Single(sounds);
        Assert.Same(waves.Samples[0], sound.Sample);
        Assert.Equal(new SoundSettings(100, 22050, 32), sound.Settings);

        player.Advance(0.9);
        Assert.Single(sounds);
        player.Advance(0.2); // At 1 s the song begins again
        Assert.Equal(2, sounds.Count);
    }

    [Fact]
    public void FirstRecordingTest()
    {
        var song = XMidiSequence.Load(Song(0xc1, 121, 0x91, 72, 127, 10, 0x91, 79, 127, 10, 0xc1, 5, 0x91, 60, 127, 10, 0xff, 0x2f, 0));
        var sounds = new List<Sound>();
        var waves = Waves((121, 69), (121, 80));
        new AmbientSongPlayer(song, waves, (sample, settings) => { sounds.Add(new Sound(sample, settings)); return sounds[^1]; }).Advance(0);
        Assert.Equal([waves.Samples[0], waves.Samples[0]], sounds.Select(x => x.Sample)); // Nothing for the instrument without a recording
    }

    [Fact]
    public void FourVoicesTest()
    {
        var song = XMidiSequence.Load(Song(0xc1, 120, 0x91, 60, 1, 10, 0x91, 61, 1, 10, 0x91, 62, 1, 10, 0x91, 63, 1, 10, 0x91, 64, 1, 10, 0xff, 0x2f, 0));
        var sounds = new List<Sound>();
        var player = new AmbientSongPlayer(song, Waves((120, 60)), (sample, settings) => { sounds.Add(new Sound(sample, settings)); return sounds[^1]; });
        player.Advance(0);
        Assert.Equal([false, true, true, true, true], sounds.Select(x => x.IsPlaying));
        player.Stop();
        Assert.DoesNotContain(sounds, x => x.IsPlaying);
    }

    [Fact]
    public void MapMusicTest()
    {
        // The lists are found wherever they are
        var program = new byte[1000];
        void Write(int index, int value) => BinaryPrimitives.WriteUInt16LittleEndian(program.AsSpan(333 + 2 * index), (ushort)value);
        for (int i = 0; i < 4; i++) Write(i, i + 1);
        Write(16, 17); Write(58, 9);
        Write(60, 15); Write(60 + 16, 7);

        var table = MapMusicTable.Find(program);
        Assert.True(table.TryGet(1, out int song, out int ambient)); Assert.Equal((1, 15), (song, ambient));
        Assert.True(table.TryGet(5, out song, out ambient)); Assert.Equal((0, 0), (song, ambient)); // Silence
        Assert.True(table.TryGet(17, out song, out ambient)); Assert.Equal((17, 7), (song, ambient));
        Assert.True(table.TryGet(59, out song, out _)); Assert.Equal(9, song);
        Assert.False(table.TryGet(0, out _, out _)); // Everything stays as it is
        Assert.False(table.TryGet(60, out _, out _));
        Assert.False(table.TryGet(255, out _, out _));
        Assert.Null(MapMusicTable.Find(new byte[1000]));
    }
}
