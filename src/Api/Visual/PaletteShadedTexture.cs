using System;
using System.Collections.Generic;

namespace UAlbion.Api.Visual;

/// <summary>
/// A true-colour picture that still follows the palette of the game.
/// Each texel holds the palette index of the original picture in its alpha byte, and in r, g, b how
/// much brighter or darker the texel is than that palette entry: colour = (entry + 16) * value / 128 - 16.
/// 128 is the entry itself, 255 about twice as bright. The 16 leaves room for detail in very dark places,
/// where a plain factor could not make anything out of an entry with a channel of 0.
/// Shown with the palette it was painted for it has its own true colours. With any other palette (another
/// map, night, the next step of a colour cycle) it changes in the same way as the original picture does.
/// </summary>
public class PaletteShadedTexture : SimpleTexture<uint>
{
    const int Neutral = 128;
    const int Bias = 16;

    PaletteShadedTexture(IAssetId id, int width, int height, IEnumerable<Region> regions) : base(id, width, height, regions) { }

    /// <summary>All palette indices that occur in the picture</summary>
    public ISet<byte> UsedIndices { get; } = new HashSet<byte>();

    public static byte PaletteIndex(uint texel) => (byte)(texel >> 24);

    /// <summary>The colour of a texel under the given palette row, always opaque.</summary>
    public static uint Shade(uint texel, ReadOnlySpan<uint> palette)
    {
        uint entry = palette[PaletteIndex(texel)];
        return Channel(texel, entry, 0) | Channel(texel, entry, 8) | Channel(texel, entry, 16) | 0xff000000;

        static uint Channel(uint texel, uint entry, int shift)
        {
            int value = (((int)(entry >> shift & 0xff) + Bias) * (int)(texel >> shift & 0xff) + Neutral / 2) / Neutral - Bias;
            return (uint)Math.Clamp(value, 0, 255) << shift;
        }
    }

    /// <summary>
    /// Builds the texture from a true-colour replacement and the 8-bit picture it replaces.
    /// Returns null when the two do not belong together (different number of frames).
    /// </summary>
    /// <param name="replacement">The larger true-colour picture</param>
    /// <param name="original">The picture of the game</param>
    /// <param name="palette">The 256 colours that the replacement was painted with</param>
    public static PaletteShadedTexture Build(IReadOnlyTexture<uint> replacement, IReadOnlyTexture<byte> original, ReadOnlySpan<uint> palette)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        ArgumentNullException.ThrowIfNull(original);
        if (palette.Length < 256) throw new ArgumentOutOfRangeException(nameof(palette), "Expected 256 colours");
        if (replacement.Regions.Count != original.Regions.Count)
            return null;

        var result = new PaletteShadedTexture(replacement.Id, replacement.Width, replacement.Height, replacement.Regions);
        Span<bool> used = stackalloc bool[256];
        for (int i = 0; i < replacement.Regions.Count; i++)
        {
            var source = original.GetRegionBuffer(i);
            if (source.Width == 0 || source.Height == 0)
                return null;
            BuildFrame(replacement.GetRegionBuffer(i), source, palette, result.GetMutableRegionBuffer(i), used);
        }

        for (int i = 0; i < used.Length; i++)
            if (used[i])
                result.UsedIndices.Add((byte)i);

        TextureScale.Set(result, TextureScale.Get(replacement));
        return result;
    }

    static void BuildFrame(
        ReadOnlyImageBuffer<uint> from,
        ReadOnlyImageBuffer<byte> original,
        ReadOnlySpan<uint> palette,
        ImageBuffer<uint> to,
        Span<bool> used)
    {
        // An index is transparent when most of its pixels are transparent in the replacement
        Span<int> balance = stackalloc int[256];
        Span<bool> present = stackalloc bool[256];
        balance.Clear();
        present.Clear();
        for (int y = 0; y < original.Height; y++)
        {
            for (int x = 0; x < original.Width; x++)
            {
                byte index = original.Buffer[y * original.Stride + x];
                int cx = (2 * x + 1) * from.Width / (2 * original.Width);
                int cy = (2 * y + 1) * from.Height / (2 * original.Height);
                present[index] = true;
                balance[index] += IsOpaque(from.Buffer[cy * from.Stride + cx]) ? -1 : 1;
            }
        }

        byte mostTransparent = 0;
        Span<bool> solid = stackalloc bool[256];
        for (int i = 0; i < 256; i++)
        {
            solid[i] = present[i] && balance[i] <= 0;
            if (balance[i] > 0 && balance[i] > balance[mostTransparent])
                mostTransparent = (byte)i;
        }

        for (int y = 0; y < from.Height; y++)
        {
            int oy = y * original.Height / from.Height;
            for (int x = 0; x < from.Width; x++)
            {
                int ox = x * original.Width / from.Width;
                uint colour = from.Buffer[y * from.Stride + x];
                byte own = original.Buffer[oy * original.Stride + ox];
                uint texel;
                if (IsOpaque(colour))
                {
                    byte index = FindIndex(colour, original, ox, oy, palette, solid);
                    texel = Encode(colour, palette[index], index);
                }
                else
                {
                    byte index = present[own] && !solid[own] ? own : mostTransparent;
                    texel = Encode(0, 0, index);
                }

                to.Buffer[y * to.Stride + x] = texel;
                used[PaletteIndex(texel)] = true;
            }
        }
    }

    // The entry the original has at this place, or close by, that is most like the colour. Looking around the place
    // first keeps apart entries that look the same but behave differently, e.g. one of them belongs to a colour cycle.
    static byte FindIndex(uint colour, ReadOnlyImageBuffer<byte> original, int ox, int oy, ReadOnlySpan<uint> palette, ReadOnlySpan<bool> solid)
    {
        byte own = original.Buffer[oy * original.Stride + ox];
        int best = own, bestError = solid[own] ? Error(colour, palette[own]) : int.MaxValue;
        for (int y = Math.Max(0, oy - 1); y <= Math.Min(original.Height - 1, oy + 1); y++)
        {
            for (int x = Math.Max(0, ox - 1); x <= Math.Min(original.Width - 1, ox + 1); x++)
            {
                byte index = original.Buffer[y * original.Stride + x];
                if (index == best || !solid[index]) continue;
                int error = Error(colour, palette[index]);
                if (error >= bestError) continue;
                best = index;
                bestError = error;
            }
        }

        // Any darker colour can be made from an entry of this place, but not one that is much brighter: only then the
        // rest of the picture is searched. An entry from elsewhere may turn into quite another colour with another palette.
        if (!solid[best] || OutOfReach(colour, palette[best]) > 3 * 16 * 16)
        {
            for (int index = 0; index < 256; index++)
            {
                if (!solid[index]) continue;
                int error = Error(colour, palette[index]);
                if (error >= bestError) continue;
                best = index;
                bestError = error;
            }
        }

        return (byte)best;
    }

    static bool IsOpaque(uint colour) => colour >> 24 >= 128;

    static int Error(uint colour, uint entry)
    {
        return Channel(colour, entry) + Channel(colour >> 8, entry >> 8) + Channel(colour >> 16, entry >> 16);

        static int Channel(uint colour, uint entry)
        {
            int c = (int)(colour & 0xff), e = (int)(entry & 0xff);
            int missing = Math.Max(0, c - Brightest(e));
            return (c - e) * (c - e) + 8 * missing * missing;
        }
    }

    static int Brightest(int entry) => (entry + Bias) * 255 / Neutral - Bias;

    static int OutOfReach(uint colour, uint entry)
    {
        return Channel(colour, entry) + Channel(colour >> 8, entry >> 8) + Channel(colour >> 16, entry >> 16);

        static int Channel(uint colour, uint entry)
        {
            int missing = Math.Max(0, (int)(colour & 0xff) - Brightest((int)(entry & 0xff)));
            return missing * missing;
        }
    }

    static uint Encode(uint colour, uint entry, byte index)
    {
        return Channel(colour, entry, 0) | Channel(colour, entry, 8) | Channel(colour, entry, 16) | ((uint)index << 24);

        static uint Channel(uint colour, uint entry, int shift)
        {
            uint c = (colour >> shift & 0xff) + Bias, e = (entry >> shift & 0xff) + Bias;
            return Math.Min(255, (c * Neutral + e / 2) / e) << shift;
        }
    }
}
