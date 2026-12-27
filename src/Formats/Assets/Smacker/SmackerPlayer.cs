using System;

namespace UAlbion.Formats.Assets.Smacker;

/// <summary>Decodes the pictures of a film one after the other. Each builds on the one before, so there is no way back.</summary>
public class SmackerPlayer
{
    const int BlockSize = 4;
    readonly SmackerFile _film;
    readonly SmackerWordTree _maps;
    readonly SmackerWordTree _colours;
    readonly SmackerWordTree _pixels;
    readonly SmackerWordTree _types;

    internal SmackerPlayer(SmackerFile film)
    {
        _film = film;
        Pixels = new byte[film.Width * film.Height];
        Array.Fill(Palette, 0xff000000);

        var bits = film.Trees;
        _maps = new SmackerWordTree(bits);
        _colours = new SmackerWordTree(bits);
        _pixels = new SmackerWordTree(bits);
        _types = new SmackerWordTree(bits);
    }

    /// <summary>The number of the picture that can be seen. -1 before the first call of <see cref="NextFrame"/></summary>
    public int Frame { get; private set; } = -1;
    public byte[] Pixels { get; }
    public uint[] Palette { get; } = new uint[256];
    public bool PaletteChanged { get; private set; }

    /// <summary>False when the film is over</summary>
    public bool NextFrame()
    {
        if (Frame + 1 >= _film.FrameCount)
            return false;

        var (palette, _, picture) = _film.GetFrame(++Frame);
        PaletteChanged = !palette.IsEmpty;
        if (PaletteChanged)
            ReadPalette(palette.Span);

        ReadPicture(new SmackerBitReader(picture.ToArray(), 0, picture.Length));
        return true;
    }

    void ReadPalette(ReadOnlySpan<byte> data)
    {
        var old = (uint[])Palette.Clone();
        int colour = 0;
        for (int i = 0; i < data.Length && colour < 256;)
        {
            int b = data[i++];
            if ((b & 0x80) != 0) // So many stay as they are
            {
                colour += (b & 0x7f) + 1;
            }
            else if ((b & 0x40) != 0) // So many are taken from another place
            {
                int from = i < data.Length ? data[i++] : 0;
                for (int n = (b & 0x3f) + 1; n > 0 && colour < 256 && from < 256; n--)
                    Palette[colour++] = old[from++];
            }
            else if (i + 1 < data.Length)
            {
                Palette[colour++] = 0xff000000 | Expand(b) | Expand(data[i]) << 8 | Expand(data[i + 1]) << 16;
                i += 2;
            }
        }

        static uint Expand(int sixBits) => (uint)((sixBits & 0x3f) << 2 | (sixBits & 0x3f) >> 4);
    }

    void ReadPicture(SmackerBitReader bits)
    {
        _maps.Reset();
        _colours.Reset();
        _pixels.Reset();
        _types.Reset();

        int columns = _film.Width / BlockSize;
        int blocks = columns * (_film.Height / BlockSize);
        for (int block = 0; block < blocks && !bits.AtEnd;)
        {
            int type = _types.Decode(bits);
            int run = RunLength(type >> 2 & 0x3f);
            for (; run > 0 && block < blocks; run--, block++)
            {
                var target = Pixels.AsSpan(block / columns * BlockSize * _film.Width + block % columns * BlockSize);
                switch (type & 3)
                {
                    case 0: TwoColours(bits, target); break;
                    case 1: SixteenPixels(bits, target); break;
                    case 2: break; // As it was
                    case 3:
                        for (int y = 0; y < BlockSize; y++)
                            target.Slice(y * _film.Width, BlockSize).Fill((byte)(type >> 8));
                        break;
                }
            }
        }
    }

    static int RunLength(int code) => code < 59 ? code + 1 : 128 << (code - 59);

    void TwoColours(SmackerBitReader bits, Span<byte> target)
    {
        int colours = _colours.Decode(bits);
        int map = _maps.Decode(bits);
        for (int i = 0; i < BlockSize * BlockSize; i++, map >>= 1)
            target[i / BlockSize * _film.Width + i % BlockSize] = (byte)((map & 1) != 0 ? colours >> 8 : colours);
    }

    void SixteenPixels(SmackerBitReader bits, Span<byte> target)
    {
        for (int y = 0; y < BlockSize; y++)
        {
            var row = target.Slice(y * _film.Width, BlockSize);
            int right = _pixels.Decode(bits);
            int left = _pixels.Decode(bits);
            row[0] = (byte)left;
            row[1] = (byte)(left >> 8);
            row[2] = (byte)right;
            row[3] = (byte)(right >> 8);
        }
    }
}
