using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace UAlbion.Formats.Assets.Smacker;

/// <summary>
/// A film in the Smacker format (.SMK, version 2), as the intro and the credits on the CD. Written from the public description of the format
/// at https://wiki.multimedia.cx/index.php/Smacker
/// </summary>
public class SmackerFile
{
    const int HeaderSize = 104;
    const int Tracks = 7;
    const int LongestSound = 1 << 28; // Bytes. The one of the intro has less than 4 millions
    readonly byte[] _data;
    readonly (int Offset, int Size, byte Type)[] _frames;
    readonly int _treesOffset;
    readonly int _treesSize;
    byte[] _digest;

    public SmackerFile(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        if (data.Length < HeaderSize || data[0] != 'S' || data[1] != 'M' || data[2] != 'K' || data[3] != '2')
            throw new InvalidDataException("Not a Smacker film of version 2");

        Width = Int(4);
        Height = Int(8);
        FrameCount = Int(12);
        if (Width is <= 0 or > 4096 || Height is <= 0 or > 4096 || Width % 4 != 0 || Height % 4 != 0)
            throw new InvalidDataException($"Smacker: pictures of {Width}x{Height} are not supported");

        // Above 0: milliseconds for a picture, below: hundredths of a millisecond
        int rate = Int(16);
        FrameSeconds = rate switch { > 0 => rate / 1000.0, < 0 => -(double)rate / 100000, 0 => 0.1 };

        int flags = Int(20);
        if ((flags & 6) != 0)
            throw new InvalidDataException("Smacker: films with half of the lines are not supported");

        _treesSize = Int(52);
        int rates = Int(72); // Of the first track, the only one that is played
        SampleRate = (rates & 0x4000_0000) != 0 ? rates & 0xff_ffff : 0;
        AudioCompressed = (rates & unchecked((int)0x8000_0000)) != 0;
        AudioIs16Bit = (rates & 0x2000_0000) != 0;
        AudioIsStereo = (rates & 0x1000_0000) != 0;
        if ((rates & 0x0c00_0000) != 0)
            throw new InvalidDataException("Smacker: sound of later versions is not supported");

        // A picture that leads back to the beginning may follow the last one. It isn't needed.
        long wanted = FrameCount + ((flags & 1) != 0 ? 1L : 0);
        if (FrameCount <= 0 || HeaderSize + 5 * wanted + _treesSize > data.Length || _treesSize < 0)
            throw new InvalidDataException("Smacker: the film is damaged");

        int entries = (int)wanted;
        _treesOffset = HeaderSize + 5 * entries;
        _frames = new (int, int, byte)[FrameCount];
        long offset = _treesOffset + _treesSize;
        for (int i = 0; i < FrameCount; i++)
        {
            int size = Int(HeaderSize + 4 * i) & ~3; // The lowest bits are flags
            if (size < 0 || offset + size > data.Length)
                throw new InvalidDataException($"Smacker: picture {i} is missing");

            _frames[i] = ((int)offset, size, data[HeaderSize + 4 * entries + i]);
            offset += size;
        }
    }

    /// <summary>SHA-256 of the whole file</summary>
    public ReadOnlySpan<byte> Digest => _digest ??= SHA256.HashData(_data);

    public int Width { get; }
    public int Height { get; }
    public int FrameCount { get; }
    public double FrameSeconds { get; }
    public double DurationSeconds => FrameCount * FrameSeconds;

    /// <summary>0 for a silent film</summary>
    public int SampleRate { get; }
    public bool AudioIs16Bit { get; }
    public bool AudioIsStereo { get; }
    bool AudioCompressed { get; }

    public SmackerPlayer Play() => new(this);

    internal SmackerBitReader Trees => new(_data, _treesOffset, _treesSize);

    /// <summary>The parts of a picture: colours, sound of the first track and picture. Each may be empty.</summary>
    internal (ReadOnlyMemory<byte> Palette, ReadOnlyMemory<byte> Audio, ReadOnlyMemory<byte> Picture) GetFrame(int index)
    {
        var (offset, size, type) = _frames[index];
        var rest = new ReadOnlyMemory<byte>(_data, offset, size);
        var palette = ReadOnlyMemory<byte>.Empty;
        var audio = ReadOnlyMemory<byte>.Empty;
        if ((type & 1) != 0)
            palette = Take(ref rest, rest.Length > 0 ? rest.Span[0] * 4 : 0)[1..];

        for (int track = 0; track < Tracks; track++)
        {
            if ((type & (2 << track)) == 0)
                continue;

            var chunk = Take(ref rest, rest.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(rest.Span) : 0)[4..];
            if (track == 0)
                audio = chunk;
        }

        return (palette, audio, rest);

        ReadOnlyMemory<byte> Take(ref ReadOnlyMemory<byte> from, int count)
        {
            if (count < 4 || count > from.Length)
                throw new InvalidDataException($"Smacker: picture {index} is damaged");
            var result = from[..count];
            from = from[count..];
            return result;
        }
    }

    /// <summary>The whole sound of the film in the form given by <see cref="AudioIs16Bit"/> and <see cref="AudioIsStereo"/></summary>
    public byte[] DecodeAudio()
    {
        if (SampleRate == 0)
            return [];

        var result = new MemoryStream();
        for (int i = 0; i < FrameCount; i++)
        {
            var chunk = GetFrame(i).Audio;
            if (chunk.IsEmpty)
                continue;

            if (AudioCompressed) SmackerAudio.Decode(chunk.ToArray(), result);
            else result.Write(chunk.Span);

            if (result.Length > LongestSound)
                throw new InvalidDataException("Smacker: the sound is damaged");
        }

        return result.ToArray();
    }

    int Int(int offset) => BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(offset));
}
