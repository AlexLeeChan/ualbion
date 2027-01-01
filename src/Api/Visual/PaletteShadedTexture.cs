using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace UAlbion.Api.Visual;

/// <summary>
/// A true-colour picture that still follows the palette of the game.
/// Each texel holds the palette index of the original picture in its alpha byte, and in r, g, b how
/// much brighter or darker the texel is than that palette entry: colour = (entry + 16) * value / 128 - 16.
/// 128 is the entry itself, 255 about twice as bright. The 16 leaves room for detail in very dark places,
/// where a plain factor could not make anything out of an entry with a channel of 0.
/// Shown with the palette it was painted for it has its own true colours. With any other palette (another
/// map, night, the next step of a colour cycle) it changes in the same way as the original picture does.
/// For another map that alone isn't good enough: two entries that look alike with the one palette can be quite
/// different with the other, and then neighbours in a smooth face become coloured speckles. See <see cref="For"/>.
/// </summary>
public class PaletteShadedTexture : SimpleTexture<uint>
{
    const int Neutral = 128;
    const int Bias = 16;
    const int Unreachable = 3 * 16 * 16; // See FindIndex

    PaletteShadedTexture(IAssetId id, int width, int height, IEnumerable<Region> regions) : base(id, width, height, regions) { }

    const int Rows = 256;
    const int FirstCommonIndex = 192; // The same in all palettes, lamps among them
    const int MostVersions = 2; // E.g. a map, and the one before
    const float LeastDetail = 0.4f, MostDetail = 2.2f;

    sealed record Version(uint[] Colours, bool[] Moving, bool IsOwn, PaletteShadedTexture Picture);

    readonly Lock _syncRoot = new();
    readonly List<Version> _versions = [];
    IReadOnlyTexture<byte> _original;
    uint[] _painted;
    bool[][] _solid; // Of each frame: the entries that are not transparent

    /// <summary>All palette indices that occur in the picture</summary>
    public ISet<byte> UsedIndices { get; } = new HashSet<byte>();

    /// <summary>The colours it was painted with</summary>
    public ReadOnlySpan<uint> Painted => _painted;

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

        var result = new PaletteShadedTexture(replacement.Id, replacement.Width, replacement.Height, replacement.Regions)
        {
            _original = original,
            _painted = palette[..Rows].ToArray(),
            _solid = new bool[replacement.Regions.Count][]
        };
        Span<bool> used = stackalloc bool[256];
        for (int i = 0; i < replacement.Regions.Count; i++)
        {
            var source = original.GetRegionBuffer(i);
            if (source.Width == 0 || source.Height == 0)
                return null;
            result._solid[i] = BuildFrame(replacement.GetRegionBuffer(i), source, palette, result.GetMutableRegionBuffer(i), used);
        }

        for (int i = 0; i < used.Length; i++)
            if (used[i])
                result.UsedIndices.Add((byte)i);

        TextureScale.Set(result, TextureScale.Get(replacement));
        return result;
    }

    /// <summary>
    /// The same picture for a place with another palette. Each texel keeps its entry, so whatever moves, shines or is a hole still does, but how much brighter it is than that entry
    /// is worked out anew: the colours are those of the original there, softly enlarged, and from the replacement comes what is light and dark in them.
    /// With the palette it was painted with it is the very same object
    /// </summary>
    /// <param name="palette">Of the place</param>
    /// <param name="keepsColours">It looks as it was painted, whatever the palette does to the original. It still gets darker like everything else</param>
    public PaletteShadedTexture For(IPalette palette, bool keepsColours = false)
    {
        lock (_syncRoot) // Whoever needs the same one waits for it
        {
            if (Find(palette, keepsColours) is { } known)
                return known;

            var version = new Version(palette.Texture.PixelData[..Rows].ToArray(), MovingEntries(palette), keepsColours, new PaletteShadedTexture(Id, Width, Height, Regions));
            var used = new bool[Regions.Count][];
            if (Thread.CurrentThread.Priority < ThreadPriority.Normal) // Beside the game, see QuietWork
                for (int i = 0; i < used.Length; i++)
                    used[i] = Recolour(i, version);
            else
                Parallel.For(0, used.Length, i => used[i] = Recolour(i, version));

            for (int i = 0; i < Rows; i++)
                if (used.Any(x => x[i]))
                    version.Picture.UsedIndices.Add((byte)i);

            TextureScale.Set(version.Picture, TextureScale.Get(this));
            if (_versions.Count == MostVersions)
                _versions.RemoveAt(0);
            _versions.Add(version);
            return version.Picture;
        }
    }

    /// <summary>As <see cref="For"/>, but null if that is still to be worked out</summary>
    public PaletteShadedTexture Find(IPalette palette, bool keepsColours = false)
    {
        if (palette?.Texture is not { Width: Rows } rows || _original == null)
            return this;

        var colours = rows.PixelData[..Rows];
        bool isSame = true;
        foreach (byte index in UsedIndices)
            isSame &= colours[index] == _painted[index];
        if (isSame)
            return this;

        var moving = MovingEntries(palette);
        lock (_syncRoot)
            foreach (var old in _versions)
                if (old.IsOwn == keepsColours && colours.SequenceEqual(old.Colours) && moving.AsSpan().SequenceEqual(old.Moving))
                    return old.Picture;
        return null;
    }

    static bool[] MovingEntries(IPalette palette)
    {
        var moving = new bool[Rows];
        foreach (var (index, _) in palette.AnimatedEntries)
            moving[index] = true;
        return moving;
    }

    static Vector4 ToVector(uint colour) => new(colour & 0xff, colour >> 8 & 0xff, colour >> 16 & 0xff, 1);
    static uint ToColour(Vector4 x)
    {
        x = Vector4.Clamp(x, Vector4.Zero, new Vector4(255)) + new Vector4(0.5f);
        return (uint)x.X | (uint)x.Y << 8 | (uint)x.Z << 16 | 0xff000000;
    }

    static float Light(Vector4 colour) => 0.299f * colour.X + 0.587f * colour.Y + 0.114f * colour.Z + Bias;

    bool[] Recolour(int frame, Version version)
    {
        var used = new bool[Rows];
        var original = _original.GetRegionBuffer(frame);
        var from = GetRegionBuffer(frame);
        var to = version.Picture.GetMutableRegionBuffer(frame);
        var solid = _solid[frame];
        uint[] colours = version.Colours;
        int w = original.Width, h = original.Height;

        // What a texel may turn to if its own entry is much too dark for the new colour
        var allowed = new bool[Rows];
        for (int i = 0; i < FirstCommonIndex; i++)
            allowed[i] = solid[i] && !version.Moving[i];

        // The original with both palettes. The transparent pixels count nothing
        var here = new Vector4[w * h];
        var there = new Vector4[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (original.Buffer[y * original.Stride + x] is var index && solid[index])
                    (here[y * w + x], there[y * w + x]) = (ToVector(_painted[index]), ToVector(colours[index]));

        var columns = new (int Left, int Right, float Part)[from.Width];
        for (int x = 0; x < from.Width; x++)
            columns[x] = Between(x, from.Width, w);

        var hereRow = new Vector4[w];
        var thereRow = new Vector4[w];
        for (int y = 0; y < from.Height; y++)
        {
            var (top, bottom, down) = Between(y, from.Height, h);
            for (int x = 0; x < w; x++)
            {
                hereRow[x] = Vector4.Lerp(here[top * w + x], here[bottom * w + x], down);
                thereRow[x] = Vector4.Lerp(there[top * w + x], there[bottom * w + x], down);
            }

            int oy = y * h / from.Height;
            for (int x = 0; x < from.Width; x++)
            {
                uint texel = from.Buffer[y * from.Stride + x];
                byte index = PaletteIndex(texel);
                if (solid[index])
                {
                    uint colour = Shade(texel, _painted);
                    if (!version.IsOwn)
                    {
                        var (left, right, part) = columns[x];
                        var a = Vector4.Lerp(hereRow[left], hereRow[right], part);
                        var b = Vector4.Lerp(thereRow[left], thereRow[right], part);
                        (a, b) = a.W > 0.001f ? (a / a.W, b / b.W) : (ToVector(_painted[index]), ToVector(colours[index])); // At the edge the replacement may be a little larger
                        float detail = Math.Clamp(Light(ToVector(colour)) / Light(a), LeastDetail, MostDetail);
                        colour = ToColour((b + new Vector4(Bias)) * detail - new Vector4(Bias));
                    }

                    if (index < FirstCommonIndex && (version.IsOwn ? version.Moving[index] || IsOutOfReach(colour, colours[index]) : !version.Moving[index] && IsOutOfReach(colour, colours[index])))
                        index = FindAllowed(colour, index, original, x * w / from.Width, oy, version, allowed);
                    texel = Encode(colour, colours[index], index);
                }

                used[PaletteIndex(texel)] = true;
                to.Buffer[y * to.Stride + x] = texel;
            }
        }

        return used;
    }

    static (int Left, int Right, float Part) Between(int place, int size, int originalSize)
    {
        float middle = (place + 0.5f) * originalSize / size - 0.5f;
        int left = (int)MathF.Floor(middle);
        return (Math.Max(left, 0), Math.Min(left + 1, originalSize - 1), middle - left);
    }

    static byte FindAllowed(uint colour, byte index, ReadOnlyImageBuffer<byte> original, int x, int y, Version version, bool[] allowed)
    {
        byte best = FindIndex(colour, original, x, y, version.Colours, allowed);
        if (version.IsOwn && (!allowed[best] || IsOutOfReach(colour, version.Colours[best])))
        {
            // The colours have nothing to do with those of the original there, so any entry will do that stays as it is. Not 0, that is a hole
            int bestError = int.MaxValue;
            for (int i = 1; i < FirstCommonIndex; i++)
            {
                if (version.Moving[i] || Error(colour, version.Colours[i]) is var error && error >= bestError) continue;
                (best, bestError) = ((byte)i, error);
            }

            return best;
        }

        return allowed[best] && (version.IsOwn || Error(colour, version.Colours[best]) < Error(colour, version.Colours[index])) ? best : index;
    }

    static bool IsOutOfReach(uint colour, uint entry) => OutOfReach(colour, entry) > Unreachable;

    /// <returns>Which entries are not transparent</returns>
    static bool[] BuildFrame(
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
        var solid = new bool[256];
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

        return solid;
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
        if (!solid[best] || IsOutOfReach(colour, palette[best]))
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
