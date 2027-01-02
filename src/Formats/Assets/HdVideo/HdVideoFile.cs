using System;
using System.Buffers.Binary;
using System.IO;

namespace UAlbion.Formats.Assets.HdVideo;

/// <summary>
/// The pictures of a film or an animation in a higher resolution (.hdv): one JPEG after the other, without sound, colours or times of their own. All of that comes from the
/// original, and the file says by its SHA-256 which one it was made from: another edition has other pictures. It stays open, a picture is only read when it is asked for.
///   0 "AHDV", 4 version (16 bits), 6 number of the animation (16), 8 width and height (16 each), 12 those of the original (16 each), 16 number of pictures (32),
///   20 SHA-256 of the original, 52 CRC-32 of the table (32), 56 the table: for each picture its offset (64), length (32) and CRC-32 (32)
/// </summary>
public sealed class HdVideoFile : IDisposable
{
    public const int Version = 1;
    const int HeaderSize = 56;
    const int EntrySize = 16;
    const int LargestSide = 8192;
    const int MostPictures = 100_000;
    const int LargestPicture = 1 << 26; // Bytes
    readonly Stream _stream;
    readonly (long Offset, int Length, uint Crc)[] _pictures;

    /// <param name="stream">Belongs to this from now on, also if something is wrong with it</param>
    public HdVideoFile(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
        try
        {
            Span<byte> header = stackalloc byte[HeaderSize];
            stream.ReadExactly(header);
            if (!header[..4].SequenceEqual("AHDV"u8)) throw new InvalidDataException("it is no HD film");
            if (U16(header, 4) != Version) throw new InvalidDataException($"it has version {U16(header, 4)}, and not {Version}");

            (Id, Width, Height, OriginalWidth, OriginalHeight) = (U16(header, 6), U16(header, 8), U16(header, 10), U16(header, 12), U16(header, 14));
            Scale = OriginalWidth > 0 ? Width / OriginalWidth : 0;
            if (Scale < 1 || OriginalHeight < 1 || Width != Scale * OriginalWidth || Height != Scale * OriginalHeight || Math.Max(Width, Height) > LargestSide)
                throw new InvalidDataException($"{Width}x{Height} does not fit to the {OriginalWidth}x{OriginalHeight} of the original");

            uint count = U32(header, 16);
            if (count is 0 or > MostPictures)
                throw new InvalidDataException($"it says that it has {count} pictures");

            Digest = header.Slice(20, 32).ToArray();
            var table = new byte[count * EntrySize];
            stream.ReadExactly(table);
            if (Crc32.Of(table) != U32(header, 52))
                throw new InvalidDataException("the list of the pictures is damaged");

            _pictures = new (long, int, uint)[count];
            for (int i = 0; i < _pictures.Length; i++)
            {
                var entry = table.AsSpan(i * EntrySize, EntrySize);
                ulong offset = BinaryPrimitives.ReadUInt64LittleEndian(entry);
                uint length = U32(entry, 8);
                if (length is 0 or > LargestPicture || offset > (ulong)stream.Length || offset + length > (ulong)stream.Length)
                    throw new InvalidDataException($"it is too short, picture {i} is missing");
                _pictures[i] = ((long)offset, (int)length, U32(entry, 12));
            }
        }
        catch (EndOfStreamException)
        {
            stream.Dispose();
            throw new InvalidDataException("it is too short");
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public int Id { get; }
    public int Width { get; }
    public int Height { get; }
    public int OriginalWidth { get; }
    public int OriginalHeight { get; }

    /// <summary>How many points there are for one of the original, in both directions</summary>
    public int Scale { get; }
    public int Count => _pictures.Length;

    /// <summary>SHA-256 of what it was made from: the file of a film, the entry of an animation in its library</summary>
    public byte[] Digest { get; }

    /// <summary>The bytes of a JPEG. Only for one thread at a time</summary>
    /// <param name="buffer">Grows if it has to</param>
    /// <returns>How many of them belong to the picture</returns>
    public int Read(int picture, ref byte[] buffer)
    {
        var (offset, length, crc) = _pictures[picture];
        if (buffer == null || buffer.Length < length)
            buffer = new byte[length + length / 4];

        _stream.Position = offset;
        _stream.ReadExactly(buffer, 0, length);
        if (Crc32.Of(buffer.AsSpan(0, length)) != crc)
            throw new InvalidDataException("its bytes are not those it was made with");
        return length;
    }

    public void Dispose() => _stream.Dispose();
    static int U16(ReadOnlySpan<byte> from, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(from[offset..]);
    static uint U32(ReadOnlySpan<byte> from, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(from[offset..]);
}
