using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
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
    const int MostVersions = 3; // E.g. a map, the one before and the next one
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
            for (int i = 0; i < _versions.Count; i++)
            {
                var old = _versions[i];
                if (old.IsOwn != keepsColours || !colours.SequenceEqual(old.Colours) || !moving.AsSpan().SequenceEqual(old.Moving))
                    continue;
                _versions.RemoveAt(i); // The one that nobody has asked for the longest time goes first
                _versions.Add(old);
                return old.Picture;
            }

        return null;
    }

    static bool[] MovingEntries(IPalette palette)
    {
        var moving = new bool[Rows];
        foreach (var (index, _) in palette.AnimatedEntries)
            moving[index] = true;
        return moving;
    }

    static readonly Vector4 Weights = new(0.299f, 0.587f, 0.114f, 0); // How light a colour looks
    static readonly Vector4 Darkest = new(Bias, Bias, Bias, 0), Brightest16 = new(255 + Bias, 255 + Bias, 255 + Bias, 0);

    /// <summary>The colours from here on are all <see cref="Bias"/> brighter than they are</summary>
    static Vector4 ToVector(uint colour) => Unpack(colour & 0xffffff) + Darkest;
    static uint ToColour(Vector4 x) => Pack(x - Darkest + new Vector4(0.5f)) | 0xff000000;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector4 Unpack(uint x) => Vector128.ConvertToSingle(Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalar(x).AsByte())).AsInt32()).AsVector4();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Pack(Vector4 x)
    {
        var whole = Vector128.ConvertToInt32(x.AsVector128()).AsUInt32(); // Cut off, not rounded
        var narrow = Vector128.Narrow(whole, whole);
        return Vector128.Narrow(narrow, narrow).AsUInt32().ToScalar();
    }

    bool[] Recolour(int frame, Version version)
    {
        var solid = _solid[frame];
        var allowed = new bool[Rows]; // What a texel may turn to if its own entry is much too dark for the new colour
        var painted = new Vector4[Rows]; // What the three numbers of a texel are multiplied with
        var shown = new Vector4[Rows];
        var back = new Vector4[Rows]; // And from the colour to the numbers
        var brightest = new Vector4[Rows];
        for (int i = 0; i < Rows; i++)
        {
            allowed[i] = i < FirstCommonIndex && solid[i] && !version.Moving[i];
            painted[i] = ToVector(_painted[i]) / Neutral;
            shown[i] = ToVector(version.Colours[i]);
            back[i] = new Vector4(Neutral / shown[i].X, Neutral / shown[i].Y, Neutral / shown[i].Z, 0);
            brightest[i] = shown[i] * 255 / Neutral;
        }

        var used = new bool[Rows];
        Recolour(_original.GetRegionBuffer(frame), GetRegionBuffer(frame), version.Picture.GetMutableRegionBuffer(frame), version, solid, allowed, painted, shown, back, brightest, used);
        return used;
    }

    // The first map after the start needs it quickest: without this the program would begin with a slow version of it
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Recolour(
        ReadOnlyImageBuffer<byte> original,
        ReadOnlyImageBuffer<uint> from,
        ImageBuffer<uint> to,
        Version version,
        bool[] solid,
        bool[] allowed,
        Vector4[] painted,
        Vector4[] shown,
        Vector4[] back,
        Vector4[] brightest,
        bool[] used)
    {
        int w = original.Width, h = original.Height;
        bool isOwn = version.IsOwn;
        var moving = version.Moving;

        // The original with both palettes. W is 1, and the transparent pixels count nothing
        var here = new Vector4[w * h];
        var there = new Vector4[w * h];
        if (!isOwn)
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (original.Buffer[y * original.Stride + x] is var index && solid[index])
                        (here[y * w + x], there[y * w + x]) = (painted[index] * Neutral + Vector4.UnitW, shown[index] + Vector4.UnitW);

        var columns = new (int Left, int Right, float Part)[from.Width];
        for (int x = 0; x < columns.Length; x++)
            columns[x] = Between(x, from.Width, w);

        var hereRow = new Vector4[w];
        var thereRow = new Vector4[w];
        for (int y = 0; y < from.Height; y++)
        {
            var (top, bottom, down) = Between(y, from.Height, h);
            for (int x = 0; x < w; x++)
            {
                hereRow[x] = here[top * w + x] + (here[bottom * w + x] - here[top * w + x]) * down;
                thereRow[x] = there[top * w + x] + (there[bottom * w + x] - there[top * w + x]) * down;
            }

            int oy = y * h / from.Height;
            var source = from.Buffer.Slice(y * from.Stride, from.Width);
            var target = to.Buffer.Slice(y * to.Stride, from.Width);
            for (int x = 0; x < source.Length; x++)
            {
                uint texel = source[x];
                uint index = texel >> 24;
                if (!solid[index])
                {
                    used[index] = true;
                    target[x] = texel;
                    continue;
                }

                var colour = Vector4.Min(Vector4.Max(Unpack(texel) * painted[index], Darkest), Brightest16);
                if (!isOwn)
                {
                    var (left, right, part) = columns[x];
                    var a = hereRow[left] + (hereRow[right] - hereRow[left]) * part;
                    var b = thereRow[left] + (thereRow[right] - thereRow[left]) * part;
                    if (a.W <= 0.001f)
                        (a, b) = (painted[index] * Neutral + Vector4.UnitW, shown[index] + Vector4.UnitW); // At the edge the replacement may be a little larger
                    float detail = Vector4.Dot(colour, Weights) * a.W / Vector4.Dot(a, Weights); // W of both is the same
                    colour = Vector4.Min(Vector4.Max(b * (Math.Min(Math.Max(detail, LeastDetail), MostDetail) / a.W), Darkest), Brightest16);
                }

                var missing = Vector4.Max(colour - brightest[index], Vector4.Zero);
                bool isOut = Vector4.Dot(missing, missing) > Unreachable;
                if (index < FirstCommonIndex && (isOwn ? moving[index] || isOut : !moving[index] && isOut))
                    index = FindAllowed(ToColour(colour), (byte)index, original, x * w / from.Width, oy, version, allowed);

                used[index] = true;
                target[x] = Pack(Vector4.Min(colour * back[index] + new Vector4(0.5f), new Vector4(255))) | index << 24;
            }
        }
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
