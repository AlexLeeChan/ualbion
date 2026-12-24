using System.Linq;
using UAlbion.Game.Combat;
using Xunit;

namespace UAlbion.Game.Tests;

public class CombatGridTests
{
    static int[] Tiles(uint squares) => Enumerable.Range(0, 30).Where(x => CombatGrid.Contains(squares, x)).ToArray();

    [Fact]
    public void OnlyOneRowBelongsToBothTest()
    {
        Assert.Equal(Enumerable.Range(0, 24), Tiles(CombatGrid.MonsterArea));
        Assert.Equal(Enumerable.Range(18, 12), Tiles(CombatGrid.PartyArea));
        Assert.Equal(Enumerable.Range(18, 6), Tiles(CombatGrid.RowOf(20)));
    }

    [Fact]
    public void AroundTest()
    {
        Assert.Equal([1, 6, 7], Tiles(CombatGrid.Around(0)));
        Assert.Equal([7, 8, 9, 13, 15, 19, 20, 21], Tiles(CombatGrid.Around(14)));
        Assert.Equal([22, 28], Tiles(CombatGrid.Around(29)).Except([23])); // Not around the corner
        Assert.Equal([1, 2, 6, 7, 8, 12, 13, 14], Tiles(CombatGrid.Around(0, 2)));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(59, 1)]
    [InlineData(60, 2)]
    [InlineData(90, 3)]
    [InlineData(200, 3)]
    public void StepsTest(int speed, int steps) => Assert.Equal(steps, CombatGrid.Steps(speed));
}
