using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core.Textures;
using Xunit;
using static UAlbion.Core.Tests.TestPictures;

namespace UAlbion.Core.Tests;

/// <summary>Larger replacement pictures take the same place as the originals.</summary>
public class ScaledTextureTests
{
    /// <summary>Another thread was at it and was told to stop: whoever asks for it afterwards gets all of it</summary>
    [Fact]
    public void AfterAnInterruptionThePictureIsWhole()
    {
        var stone = new SimpleTexture<uint>(null, "Stone", 2, 2, [0xff112233, 0xff112233, 0xff112233, 0xff112233]);
        stone.AddRegion(0, 0, 2, 2);
        var texture = new CompositedTexture(null, "Walls", new TestPictures.TestPalette(1, [new uint[256]]));
        texture.AddTexture(1, stone, 0, 0, null, false);
        using var cancel = new System.Threading.CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<System.OperationCanceledException>(() => texture.Prepare(cancel.Token));
        Assert.Equal(0xff112233, texture.GetLayerBuffer(texture.GetSubImageAtTime(1, 0, false)).Buffer[0]);
    }

    [Fact]
    public void LogicalSizeIsThatOfTheOriginal()
    {
        var original = Indexed(3, 2, 1, 1, 1, 2, 2, 2);
        Assert.Equal(new Vector2(3, 2), original.LogicalSize());
        Assert.Equal(new Vector2(3, 2), Enlarged(original, Day).LogicalSize());
    }

    [Fact]
    public void TurnedPictureKeepsItsLogicalSize()
        => Assert.Equal(new Vector2(2, 3), CoreUtil.BuildTransposedTexture(Enlarged(Indexed(3, 2, 1, 1, 1, 2, 2, 2), Day)).LogicalSize());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PictureFillsAnAreaGivenInLogicalPixels(bool large)
    {
        var tile = Indexed(2, 2, 1, 2, 2, 1);
        var composited = new CompositedTexture(null, "area", new TestPalette(0, [Day]));
        composited.AddTexture(1, large ? Enlarged(tile, Day) : tile, 1, 2, 0, true, 5, 3);

        int scale = large ? Scale : 1;
        var region = composited.Regions[composited.GetSubImageAtTime(1, 0, false)];
        Assert.Equal(new Vector2(6, 5), composited.LogicalSize(region));
        var buffer = composited.GetRegionBuffer(region);
        for (int y = 0; y < region.Height; y++)
        {
            for (int x = 0; x < region.Width; x++)
            {
                int tx = x / scale - 1, ty = y / scale - 2;
                Assert.Equal(tx < 0 || ty < 0 ? 0 : Day[(tx + ty) % 2 == 0 ? 1 : 2], buffer.Buffer[y * buffer.Stride + x]);
            }
        }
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
