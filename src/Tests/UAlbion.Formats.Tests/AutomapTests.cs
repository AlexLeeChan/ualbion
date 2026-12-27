using UAlbion.Formats.Assets;
using Xunit;

namespace UAlbion.Formats.Tests;

public class AutomapTests
{
    [Fact]
    public void SavedAutomapsDontHaveTheFirstRowAndColumnTest()
    {
        var map = new Automap(6, 4); // 5 x 3 in the files of the original
        map.Set(1, 1, true);
        map.Set(5, 1, true);
        map.Set(1, 2, true);
        map.Set(5, 3, true);

        var bytes = map.Export();
        Assert.Equal([0b0011_0001, 0b0100_0000], bytes);

        var copy = new Automap(6, 4);
        copy.Import(bytes);
        for (int y = 1; y < 4; y++)
            for (int x = 1; x < 6; x++)
                Assert.Equal(map[x, y], copy[x, y]);
    }

    [Fact]
    public void AutomapsOfEarlierVersionsCanBeReadTest()
    {
        var map = new Automap(9, 9);
        map.Set(3, 4, true);
        var copy = new Automap(9, 9);
        copy.Import(map.AsBytes); // Includes the first row and column
        Assert.True(copy[3, 4]);
        Assert.False(copy[2, 3]);
    }
}
