using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core.Textures;
using Xunit;
using static UAlbion.Core.Tests.TestPictures;

namespace UAlbion.Core.Tests;

/// <summary>Larger replacement pictures take the same place as the originals.</summary>
public class ScaledTextureTests
{
    [Fact]
    public void LogicalSizeIsThatOfTheOriginal()
    {
        var original = Indexed(3, 2, 1, 1, 1, 2, 2, 2);
        Assert.Equal(new Vector2(3, 2), original.LogicalSize());
        Assert.Equal(new Vector2(3, 2), Enlarged(original, Day).LogicalSize());
    }

    // A wall of 4x2 with a picture of 1x1 hung on it at (2, 1)
    static CompositedTexture Wall(ITexture wall, ITexture overlay, IPalette palette)
    {
        var result = new CompositedTexture(null, "walls", palette);
        result.AddTexture(1, wall, 0, 0, 0, false);
        result.AddTexture(1, overlay, 2, 1, 0, false);
        return result;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void WallOverlayStaysAtItsPlace(bool largeWall, bool largeOverlay)
    {
        var wall = Indexed(4, 2, 1, 1, 1, 1, 1, 1, 1, 1);
        var overlay = Indexed(1, 1, 2);
        var composited = Wall(
            largeWall ? Enlarged(wall, Day) : wall,
            largeOverlay ? Enlarged(overlay, Day) : overlay,
            new TestPalette(0, [Day]));

        int scale = largeWall || largeOverlay ? Scale : 1;
        var region = composited.Regions[composited.GetSubImageAtTime(1, 0, false)];
        Assert.Equal(new Vector2(4, 2) * scale, region.Size);
        Assert.Equal(new Vector2(4, 2), composited.LogicalSize(region));
        var buffer = composited.GetRegionBuffer(region);
        for (int y = 0; y < region.Height; y++)
            for (int x = 0; x < region.Width; x++)
                Assert.Equal(x / scale == 2 && y / scale == 1 ? Day[2] : Day[1], buffer.Buffer[y * buffer.Stride + x]);
    }
}
