using UAlbion.Api.Visual;
using UAlbion.Game.Combat;
using Xunit;

namespace UAlbion.Game.Tests;

public class PictureRootTests
{
    // A trunk on the left that bends over and touches the ground on the right with three thin twigs
    static readonly string[] Branch =
    [
        "....###########################.........",
        "..#############################.........",
        ".#####.....................#...#...#....",
        ".#####.....................#...#...#....",
        ".#####.....................#...#...#....",
        ".#####.....................#...#...#....",
        ".#####.....................#...#...#...."
    ];

    static SimpleTexture<T> Draw<T>(T solid, int scale) where T : unmanaged
    {
        int width = Branch[0].Length * scale, height = Branch.Length * scale;
        var texture = new SimpleTexture<T>(null, width, height);
        texture.AddRegion(0, 0, width, height);
        for (int i = 0; i < width * height; i++)
            if (Branch[i / width / scale][i % width / scale] == '#')
                texture.MutablePixelData[i] = solid;
        if (scale > 1)
            TextureScale.Set(texture, scale);
        return texture;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void TheThickestPartIsTheRootTest(int scale)
    {
        Assert.Equal(3.5f - 20, PictureRoot.Find(Draw((byte)7, scale), 0));
        Assert.Equal(3.5f - 20, PictureRoot.Find(Draw(0xff112233, scale), 0));
    }
}
