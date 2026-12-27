using System;
using System.Collections.Generic;
using UAlbion.Api.Visual;

namespace UAlbion.Core.Tests;

/// <summary>Small 8-bit pictures and 4x true-colour replacements for them</summary>
static class TestPictures
{
    internal const int Scale = 4;

    internal sealed class TestPalette : IPalette
    {
        readonly (byte, int)[] _animated;

        public TestPalette(uint id, uint[][] rows, params (byte, int)[] animated)
        {
            Id = id;
            _animated = animated;
            var texture = new SimpleTexture<uint>(null, 256, rows.Length);
            for (int i = 0; i < rows.Length; i++)
            {
                texture.AddRegion(0, i, 256, 1);
                rows[i].CopyTo(texture.GetMutableRegionBuffer(i).Buffer);
            }

            Texture = texture;
        }

        public uint Id { get; }
        public string Name => "Test";
        public bool IsAnimated => _animated.Length > 0;
        public IReadOnlyTexture<uint> Texture { get; }
        public IEnumerable<(byte, int)> AnimatedEntries => _animated;
    }

    internal static uint Rgb(int r, int g, int b) => (uint)(r | g << 8 | b << 16) | 0xff000000;

    internal static uint[] Colours(params (int Index, uint Colour)[] entries)
    {
        var result = new uint[256];
        foreach (var (index, colour) in entries)
            result[index] = colour;
        return result;
    }

    internal static SimpleTexture<byte> Indexed(int width, int height, params byte[] pixels)
        => new(null, "original", width, height, pixels, [new Region(0, 0, width, height, width, height, 0)]);

    internal static SimpleTexture<uint> Enlarged(SimpleTexture<byte> original, uint[] palette, Func<int, int, uint, uint> change = null)
    {
        int w = original.Width * Scale, h = original.Height * Scale;
        var pixels = new uint[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                byte index = original.PixelData[y / Scale * original.Width + x / Scale];
                uint colour = index == 0 ? 0 : palette[index];
                pixels[y * w + x] = change == null || index == 0 ? colour : change(x, y, colour);
            }
        }

        var result = new SimpleTexture<uint>(null, "replacement", w, h, pixels, [new Region(0, 0, w, h, w, h, 0)]);
        TextureScale.Set(result, Scale);
        return result;
    }

    internal static readonly uint[] Day = Colours((1, Rgb(100, 50, 20)), (2, Rgb(20, 120, 60)), (3, Rgb(20, 120, 60)));
    internal static readonly uint[] Night = Colours((1, Rgb(50, 25, 10)), (2, Rgb(0, 30, 90)), (3, Rgb(200, 0, 0)));
}
