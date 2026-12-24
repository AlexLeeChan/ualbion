using System.Linq;
using UAlbion.Game.Combat;
using Xunit;

namespace UAlbion.Game.Tests;

public class InitiativeOrderTests
{
    static string Order(params (char Name, int Speed)[] fighters)
    {
        var list = fighters.ToList();
        InitiativeOrder.Sort(list, x => x.Speed);
        return new string(list.Select(x => x.Name).ToArray());
    }

    [Fact]
    public void TheFastestIsFirstTest()
    {
        Assert.Equal("", Order());
        Assert.Equal("a", Order(('a', 5)));
        Assert.Equal("bcad", Order(('a', 10), ('b', 50), ('c', 30), ('d', 5)));
    }

    // Among equals the order is that of the original, worked out by hand with its way of sorting
    [Fact]
    public void EqualSpeedTest()
    {
        Assert.Equal("abcd", Order(('a', 20), ('b', 20), ('c', 20), ('d', 20)));
        Assert.Equal("cbad", Order(('a', 20), ('b', 20), ('c', 30), ('d', 10))); // a and c change places, and b stays in between
    }
}
