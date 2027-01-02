using System;
using System.Linq;
using UAlbion.Api.Visual;
using UAlbion.Core.Textures;
using UAlbion.Core.Visual;
using Xunit;
using static UAlbion.Core.Tests.TestPictures;

namespace UAlbion.Core.Tests;

/// <summary>True-colour replacements react to the palette in the same way as the originals.</summary>
public class PaletteShadedTextureTests
{
    [Fact]
    public void ReplacementKeepsItsColoursWithItsOwnPalette()
    {
        var original = Indexed(2, 2, 1, 2, 2, 1);
        var replacement = Enlarged(original, Day, (x, y, c) => c + (uint)((x + y) % 5) * 0x030201); // small shading
        var shaded = PaletteShadedTexture.Build(replacement, original, Day);

        Assert.Equal(Scale, TextureScale.Get(shaded));
        for (int i = 0; i < shaded.PixelData.Length; i++)
        {
            uint expected = replacement.PixelData[i], actual = PaletteShadedTexture.Shade(shaded.PixelData[i], Day);
            for (int shift = 0; shift < 24; shift += 8)
                Assert.InRange((int)(actual >> shift & 0xff) - (int)(expected >> shift & 0xff), -1, 1);
        }
    }

    [Fact]
    public void ReplacementFollowsAnotherPaletteLikeTheOriginal()
    {
        // Entries 2 and 3 look alike by day and very different at night: only the place tells which one is meant.
        var original = Indexed(8, 1, 1, 1, 1, 2, 2, 3, 3, 3);
        var shaded = PaletteShadedTexture.Build(Enlarged(original, Day), original, Day);
        for (int x = 0; x < shaded.Width; x++)
            Assert.Equal(Night[original.PixelData[x / Scale]], PaletteShadedTexture.Shade(shaded.PixelData[x], Night));

        Assert.Equal([1, 2, 3], shaded.UsedIndices.Order().Select(x => (int)x));
    }

    [Fact]
    public void DetailInVeryDarkPlacesSurvives()
    {
        // Upscaled dungeons are full of colours like (14, 9, 5) where the original has (8, 4, 0) or black
        uint[] palette = Colours((1, Rgb(8, 4, 0)), (2, Rgb(0, 0, 0)));
        var original = Indexed(2, 1, 1, 2);
        var replacement = Enlarged(original, palette, (_, _, _) => Rgb(14, 9, 5));
        var shaded = PaletteShadedTexture.Build(replacement, original, palette);
        foreach (uint texel in shaded.PixelData)
            Assert.Equal(Rgb(14, 9, 5), PaletteShadedTexture.Shade(texel, palette));
    }

    [Fact]
    public void DarkDetailBelongsToItsSurroundings()
    {
        // A dark spot in a field of entry 1. Entry 4, used far away, is more like the spot but turns bright red elsewhere.
        uint spot = Rgb(20, 10, 4);
        uint[] here = [.. Day], elsewhere = [.. Day];
        here[4] = spot;
        elsewhere[4] = Rgb(255, 0, 0);
        var original = Indexed(5, 1, 1, 1, 1, 1, 4);
        var shaded = PaletteShadedTexture.Build(Enlarged(original, here, (x, _, c) => x == 4 ? spot : c), original, here);

        Assert.Equal(spot, PaletteShadedTexture.Shade(shaded.PixelData[4], here));
        Assert.Equal(spot, PaletteShadedTexture.Shade(shaded.PixelData[4], elsewhere));
    }

    [Fact]
    public void TransparentPlacesKeepTheTransparentIndex()
    {
        var original = Indexed(2, 1, 0, 1);
        var shaded = PaletteShadedTexture.Build(Enlarged(original, Day), original, Day);
        Assert.Equal(0, PaletteShadedTexture.PaletteIndex(shaded.PixelData[0]));
        Assert.Equal(1, PaletteShadedTexture.PaletteIndex(shaded.PixelData[Scale]));
    }

    // Entry 5 is the hole of this picture, entry 0 an ordinary colour, as in some walls of the game
    static readonly uint[] HolePalette = Colours((0, Rgb(200, 0, 0)), (1, Rgb(100, 50, 20)), (5, Rgb(90, 90, 90)));

    // Left half entry 1, right half entry 5. The replacement is solid for the given columns.
    static PaletteShadedTexture WithHole(int solidColumns, uint colour)
    {
        var original = Indexed(4, 1, 1, 1, 5, 5);
        var replacement = Enlarged(original, HolePalette, (x, _, _) => x < solidColumns ? colour : 0);
        return PaletteShadedTexture.Build(replacement, original, HolePalette);
    }

    [Fact]
    public void SolidPlacesNeverGetTheIndexOfTheHole()
    {
        // The colour is exactly that of entry 5 and entry 5 is next to it, yet using it would tear a hole.
        var shaded = WithHole(2 * Scale, HolePalette[5]);
        for (int x = 0; x < 2 * Scale; x++)
            Assert.Equal(1, PaletteShadedTexture.PaletteIndex(shaded.PixelData[x]));
    }

    [Fact]
    public void HolesNeverGetASolidIndex()
    {
        // The hole of the replacement is one column larger than that of the original
        var shaded = WithHole(2 * Scale - 1, HolePalette[1]);
        for (int x = 0; x < shaded.Width; x++)
            Assert.Equal(x < 2 * Scale - 1 ? 1 : 5, PaletteShadedTexture.PaletteIndex(shaded.PixelData[x]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HolesInAWallShowWhatIsBehind(bool alphaTested)
    {
        var palette = new TestPalette(0, [HolePalette]);
        var wall = new CompositedTexture(null, "wall", palette);
        if (!alphaTested) // a picture hung on a wall
            wall.AddTexture(1, Indexed(4, 1, 0, 0, 0, 0), 0, 0, null, false);
        wall.AddTexture(1, WithHole(2 * Scale, HolePalette[1]), 0, 0, 5, alphaTested);

        var region = wall.GetRegionBuffer(wall.GetSubImageAtTime(1, 0, false));
        for (int x = 0; x < 4 * Scale; x++)
            Assert.Equal(x < 2 * Scale ? HolePalette[1] : alphaTested ? 0 : HolePalette[0], region.Buffer[x]);
    }

    /// <summary>The shader of the walls has to know which colours the night doesn't change (from 192), and which shine at any distance</summary>
    [Theory]
    [InlineData(256, 0xfc)] // In the open
    [InlineData(192, 0xfa)] // In buildings and caves
    public void WallsTellWhichColoursAreSteady(int firstLuminous, int alpha)
    {
        var colours = Enumerable.Repeat(0xff102030u, 256).ToArray();
        var wall = new CompositedTexture(null, "wall", new TestPalette(0, [colours])) { FirstLuminousIndex = firstLuminous };
        wall.AddTexture(1, Indexed(4, 1, 1, 191, 192, 255), 0, 0, null, false);
        var region = wall.GetRegionBuffer(wall.GetSubImageAtTime(1, 0, false));
        Assert.Equal([0xff, 0xff, (uint)alpha, (uint)alpha], region.Buffer[..4].ToArray().Select(x => x >> 24));

        // Of a door they are one less each, so it can stand out
        wall.AddTexture(2, Indexed(4, 1, 1, 191, 192, 255), 0, 0, null, false, isMarked: true);
        region = wall.GetRegionBuffer(wall.GetSubImageAtTime(2, 0, false));
        Assert.Equal([0xfe, 0xfe, (uint)alpha - 1, (uint)alpha - 1], region.Buffer[..4].ToArray().Select(x => x >> 24));
    }

    /// <summary>
    /// Whoever shows a wall compares versions. With a palette of fewer colour cycles it gets a smaller picture inside, and the count must not begin again
    /// </summary>
    [Fact]
    public void TheVersionOfAWallAlwaysGrows()
    {
        TestPalette palette(uint id, int cycle) => cycle == 1 ? new(id, [Day]) : new(id, Enumerable.Repeat(Day, cycle).ToArray(), (1, cycle));
        var wall = new CompositedTexture(null, "wall", palette(0, 6));
        wall.AddTexture(1, Indexed(4, 1, 1, 0, 0, 1), 0, 0, 0, true);
        foreach (int cycle in (int[])[4, 2, 1]) // More than once: the former ones all count
        {
            var (version, layers) = (wall.Version, wall.ArrayLayers);
            Assert.Equal(version, wall.Version);
            wall.Palette = palette((uint)cycle, cycle);
            Assert.True(wall.Version > version, $"{version} -> {wall.Version} with a cycle of {cycle}");
            Assert.True(wall.ArrayLayers < layers);
        }
    }

    [Fact]
    public void ColouredGlassIsHalfTransparent()
    {
        var palette = new TestPalette(0, [Day]);
        var wall = new CompositedTexture(null, "wall", palette);
        wall.AddTexture(1, Indexed(4, 1, 1, 0, 0, 1), 0, 0, 0, true, tint: 2);
        var region = wall.GetRegionBuffer(wall.GetSubImageAtTime(1, 0, false));
        uint glass = Day[2] & 0xffffff | 0x80000000;
        Assert.Equal([Day[1], glass, glass, Day[1]], region.Buffer.ToArray());
    }

    /// <summary>The windows of Jirinaar and the portcullises of Kenget are painted over a solid wall. They were black.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AFrameWithoutMaskMakesHolesInTheWall(bool isGlass, bool isHd)
    {
        var palette = new TestPalette(0, [Day]);
        var wall = new CompositedTexture(null, "wall", palette);
        byte? tint = isGlass ? 2 : null;
        var (stone, frame) = (Indexed(6, 1, 1, 1, 1, 1, 1, 1), Indexed(4, 1, 3, 0, 0, 3));
        ITexture picture(SimpleTexture<byte> original) => isHd ? PaletteShadedTexture.Build(Enlarged(original, Day), original, Day) : original;
        wall.AddTexture(1, picture(stone), 0, 0, 0, true, tint: tint);
        wall.AddTexture(1, picture(frame), 1, 0, null, true, tint: tint);

        int scale = isHd ? Scale : 1;
        var region = wall.GetRegionBuffer(wall.GetSubImageAtTime(1, 0, false));
        uint hole = isGlass ? Day[2] & 0xffffff | 0x80000000 : 0;
        uint[] expected = [Day[1], Day[3], hole, hole, Day[3], Day[1]];
        for (int x = 0; x < expected.Length; x++)
            Assert.Equal(expected[x], region.Buffer[x * scale]);

        // With a mask the wall stays where the frame has nothing
        var masked = new CompositedTexture(null, "masked", palette);
        masked.AddTexture(1, picture(stone), 0, 0, 0, true, tint: tint);
        masked.AddTexture(1, picture(frame), 1, 0, 0, true, tint: tint);
        Assert.Equal(Day[1], masked.GetRegionBuffer(masked.GetSubImageAtTime(1, 0, false)).Buffer[2 * scale]);
    }

    [Fact]
    public void DifferentFrameCountIsRefused()
    {
        var original = Indexed(1, 1, 1);
        var replacement = Enlarged(original, Day);
        replacement.AddRegion(0, 0, 1, 1);
        Assert.Null(PaletteShadedTexture.Build(replacement, original, Day));
    }

    [Fact]
    public void SpritesTellTheShaderWhatTheTexelsMean()
    {
        static SpriteKeyFlags Flags(ITexture t) => new SpriteKey(t, SpriteSampler.Point, DrawLayer.Interface, 0).Flags;
        var original = Indexed(1, 1, 1);
        var replacement = Enlarged(original, Day);
        Assert.Equal(SpriteKeyFlags.UsePalette, Flags(original));
        Assert.Equal((SpriteKeyFlags)0, Flags(replacement));
        Assert.Equal(SpriteKeyFlags.ShadePalette, Flags(PaletteShadedTexture.Build(replacement, original, Day)));
    }

    [Fact]
    public void WallsFollowColourCyclesLikeTheOriginal()
    {
        uint a = Rgb(0, 0, 100), b = Rgb(0, 0, 200);
        var palette = new TestPalette(0, [Colours((1, a), (2, b)), Colours((1, b), (2, a))], (1, 2), (2, 2));
        var first = palette.Texture.GetRegionBuffer(0).Buffer.ToArray();
        var original = Indexed(4, 2, 1, 1, 1, 1, 2, 2, 2, 2);

        var expected = new CompositedTexture(null, "expected", palette);
        expected.AddTexture(1, original, 0, 0, null, false);
        var actual = new CompositedTexture(null, "actual", palette);
        actual.AddTexture(1, PaletteShadedTexture.Build(Enlarged(original, first), original, first), 0, 0, null, false);

        Assert.Equal(2, expected.GetFrameCountForLogicalId(1));
        Assert.Equal(2, actual.GetFrameCountForLogicalId(1));
        for (int frame = 0; frame < 2; frame++)
        {
            var e = expected.GetRegionBuffer(expected.GetSubImageAtTime(1, frame, false));
            var h = actual.GetRegionBuffer(actual.GetSubImageAtTime(1, frame, false));
            for (int y = 0; y < h.Height; y++)
                for (int x = 0; x < h.Width; x++)
                    Assert.Equal(e.Buffer[y / Scale * e.Stride + x / Scale], h.Buffer[y * h.Stride + x]);
        }
    }

    /// <summary>Whoever asks for the walls gets them from several threads, and beside the game it is one. Both make the same</summary>
    [Fact]
    public void SeveralThreadsMakeTheSameWalls()
    {
        CompositedTexture build()
        {
            var wall = new CompositedTexture(null, "wall", new TestPalette(0, [HolePalette, Day], (1, 2)));
            for (int i = 1; i < 60; i++)
            {
                wall.AddTexture(i, WithHole(i % 16, HolePalette[1]), 0, 0, 5, i % 2 == 0, tint: (byte?)(i % 3 == 0 ? 1 : null));
                wall.AddTexture(i, Indexed(4, 1, 1, (byte)(i % 6), 0, 1), 0, 0, 0, i % 2 == 0);
            }

            return wall;
        }

        var (one, several) = (build(), build());
        one.Prepare();
        Assert.True(one.ArrayLayers > 60);
        Assert.Equal(one.ArrayLayers, several.ArrayLayers);
        for (int i = 0; i < one.ArrayLayers; i++)
            Assert.Equal(one.GetLayerBuffer(i).Buffer.ToArray(), several.GetLayerBuffer(i).Buffer.ToArray());
    }

    // Two entries that look nearly alike with Day, and not at all with Elsewhere. 5 moves there, 200 is a lamp
    static readonly uint[] Here = Colours((1, Rgb(100, 90, 80)), (2, Rgb(104, 92, 80)), (5, Rgb(40, 60, 200)), (200, Rgb(250, 220, 90)));
    static readonly uint[] Elsewhere = Colours((1, Rgb(150, 120, 40)), (2, Rgb(20, 30, 100)), (5, Rgb(60, 80, 220)), (9, Rgb(150, 150, 150)), (200, Rgb(250, 220, 90)));
    static readonly uint[] ElsewhereLater = Colours((1, Rgb(150, 120, 40)), (2, Rgb(20, 30, 100)), (5, Rgb(90, 110, 250)), (9, Rgb(150, 150, 150)), (200, Rgb(250, 220, 90)));
    static TestPalette Other => new(2, [Elsewhere, ElsewhereLater], (5, 2));

    static (PaletteShadedTexture Picture, SimpleTexture<uint> Hd) BuildMixed()
    {
        var original = Indexed(6, 4,
            0, 1, 1, 2, 1, 0,
            1, 1, 2, 1, 1, 1,
            5, 5, 1, 1, 200, 200,
            5, 5, 1, 1, 200, 200);
        var hd = Enlarged(original, Here, (x, y, colour) => colour + (uint)(x % 3 * 0x010101));
        return (PaletteShadedTexture.Build(hd, original, Here), hd);
    }

    [Fact]
    public void WithTheSameColoursItIsTheSamePicture()
    {
        var picture = BuildMixed().Picture;
        Assert.Same(picture, picture.For(new TestPalette(1, [Here])));
        Assert.Same(picture, picture.For(new TestPalette(1, [Here]), true));
        Assert.Same(picture, picture.For(null));

        var changed = Here.ToArray();
        changed[77] = Rgb(1, 2, 3); // It doesn't use that one
        Assert.Same(picture, picture.For(new TestPalette(3, [changed])));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HolesMovementAndLampsStayWhereTheyAre(bool keepsColours)
    {
        var picture = BuildMixed().Picture;
        var other = picture.For(Other, keepsColours);
        Assert.NotSame(picture, other);
        Assert.Same(other, picture.For(Other, keepsColours)); // Worked out once
        Assert.Same(other, picture.Find(Other, keepsColours));
        Assert.Equal(TextureScale.Get(picture), TextureScale.Get(other));
        for (int i = 0; i < picture.PixelData.Length; i++)
        {
            byte before = PaletteShadedTexture.PaletteIndex(picture.PixelData[i]), after = PaletteShadedTexture.PaletteIndex(other.PixelData[i]);
            Assert.Equal(before == 0, after == 0);
            Assert.Equal(before == 200, after == 200);
            if (!keepsColours) Assert.Equal(before == 5, after == 5);
            else Assert.NotEqual(5, after); // With its own colours nothing flickers that didn't at home
            Assert.Contains(after, other.UsedIndices);
        }

        if (!keepsColours) // And it does move
            Assert.Contains(Enumerable.Range(0, other.PixelData.Length), i => PaletteShadedTexture.Shade(other.PixelData[i], Elsewhere) != PaletteShadedTexture.Shade(other.PixelData[i], ElsewhereLater));
    }

    [Fact]
    public void WithItsOwnColoursItLooksAsPaintedAndStillGetsDark()
    {
        var (picture, hd) = BuildMixed();
        var other = picture.For(Other, true);
        var night = Elsewhere.Select(x => (x >> 1 & 0x7f7f7f) | 0xff000000).ToArray();
        for (int i = 0; i < other.PixelData.Length; i++)
        {
            if (PaletteShadedTexture.PaletteIndex(other.PixelData[i]) == 0) continue;
            uint shown = PaletteShadedTexture.Shade(other.PixelData[i], Elsewhere), dark = PaletteShadedTexture.Shade(other.PixelData[i], night);
            for (int shift = 0; shift < 24; shift += 8)
            {
                int a = (int)(shown >> shift & 0xff), b = (int)(hd.PixelData[i] >> shift & 0xff), c = (int)(dark >> shift & 0xff);
                Assert.InRange(a, b - 3, b + 3);
                Assert.True(c <= a, $"{i}: {c} by night, {a} by day");
            }
        }
    }

    [Fact]
    public void OnlyTheLastPlacesAreKept()
    {
        var picture = BuildMixed().Picture;
        TestPalette other(int i) => new((uint)i, [Elsewhere.Select(x => x ^ (uint)i).ToArray()]);
        var first = picture.For(other(1));
        for (int i = 2; i <= 6; i++)
        {
            Assert.NotSame(first, picture.For(other(i)));
            Assert.Same(first, picture.Find(other(1))); // Still asked for
        }

        Assert.Null(picture.Find(other(3)));
        Assert.NotNull(picture.Find(other(6)));
    }

    /// <summary>A smooth face with entries 1 and 2 mixed must not become a chequered one that the original there hasn't got as sharply</summary>
    [Fact]
    public void AMixtureOfSimilarEntriesBecomesSoft()
    {
        var pixels = new byte[64];
        for (int i = 0; i < 64; i++) pixels[i] = (byte)((i + i / 8) % 2 + 1);
        var original = Indexed(8, 8, pixels);
        var picture = PaletteShadedTexture.Build(Enlarged(original, Here), original, Here);
        int largest(PaletteShadedTexture texture)
        {
            int most = 0;
            for (int y = 8; y < 24; y++)
                for (int x = 8; x < 24; x++)
                {
                    uint a = PaletteShadedTexture.Shade(texture.PixelData[y * 32 + x], Elsewhere), b = PaletteShadedTexture.Shade(texture.PixelData[y * 32 + x + 1], Elsewhere);
                    most = Math.Max(most, Math.Abs((int)(a & 0xff) - (int)(b & 0xff)));
                }
            return most;
        }

        Assert.True(largest(picture) > 100);
        Assert.InRange(largest(picture.For(Other)), 0, 50);
    }
}
