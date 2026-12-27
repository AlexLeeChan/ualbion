using System;
using System.Collections;
using SerdesNet;

namespace UAlbion.Formats.Assets;

public class Automap
{
    BitArray _discovered;
    public int Width { get; set; }
    public int Height => Width == 0 ? 0 : _discovered.Length / Width;

    public byte[] AsBytes
    {
        get
        {
            var length = (_discovered.Length + 7) / 8;
            var bytes = new byte[length];
            for (int i = 0; i < _discovered.Length; i++)
                bytes[i >> 3] |= (byte)(_discovered[i] ? 1 << (i & 7) : 0);
            return bytes;
        }
        set
        {
            if (value == null)
            {
                _discovered = null;
                return;
            }

            _discovered = new BitArray(value.Length * 8);
            for (int i = 0; i < _discovered.Length; i++)
                _discovered[i] = (value[i >> 3] & (1 << (i & 7))) != 0;
        }
    }

    /// <summary>
    /// Saved games don't contain the first row and column, which only exist so that coordinates can start at 1.
    /// </summary>
    public byte[] Export()
    {
        int width = Width - 1;
        var bytes = new byte[(width * (Height - 1) + 7) / 8];
        for (int y = 1; y < Height; y++)
        {
            for (int x = 1; x < Width; x++)
            {
                int index = (y - 1) * width + x - 1;
                if (this[x, y])
                    bytes[index >> 3] |= (byte)(1 << (index & 7));
            }
        }

        return bytes;
    }

    public void Import(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        // Earlier versions of this program did save the additional row and column
        bool isOldLayout = bytes.Length == (Width * Height + 7) / 8 && bytes.Length != ((Width - 1) * (Height - 1) + 7) / 8;
        int offset = isOldLayout ? 0 : 1;
        int width = Width - offset;

        for (int y = offset; y < Height; y++)
        {
            for (int x = offset; x < Width; x++)
            {
                int index = (y - offset) * width + x - offset;
                Set(x, y, (index >> 3) < bytes.Length && (bytes[index >> 3] & (1 << (index & 7))) != 0);
            }
        }
    }

    public int Length => _discovered?.Length ?? 0;
    public bool this[int index] => _discovered[index];
    public bool this[int x, int y]
    {
        get
        {
            int index = y * Width + x;
            // Saved automap blobs can be byte-padded (or from a differently-sized original
            // save) — out-of-range reads count as undiscovered rather than throwing.
            return index >= 0 && index < _discovered.Length && _discovered[index];
        }
    }

    public void Set(int x, int y, bool value)
    {
        int index = y * Width + x;
        if (index >= 0 && index < _discovered.Length)
            _discovered[index] = value;
    }

    Automap() { }
    public Automap(int width, int height)
    {
        Width = width;
        _discovered = new BitArray(width * height);
    }

    public static Automap Serdes(Automap map, ISerdes s)
    {
        ArgumentNullException.ThrowIfNull(s);
        int length;
        byte[] bytes = null;
        if (s.IsReading())
        {
            map ??= new Automap();
            length = (int)s.BytesRemaining;
        }
        else
        {
            ArgumentNullException.ThrowIfNull(map);
            bytes = map.AsBytes;
            length = bytes.Length;
        }

        bytes = s.Bytes(null, bytes, length);

        if (s.IsReading())
            map.AsBytes = bytes;

        return map;
    }
}