using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Game.Entities;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>Round trips without a map</summary>
public class RoundTripRuleTests
{
    const int Width = 21, Height = 31; // 20 x 30 squares, counted from 1

    static NpcWaypoint[] Path(params (byte X, byte Y)[] entries) => [.. entries.Select(e => new NpcWaypoint(e.X, e.Y)), .. new NpcWaypoint[6]];

    // From, to for each step
    static List<(int, int)> Walk(NpcWaypoint[] path, int steps)
    {
        var state = new NpcState { WaypointIndex = 7 };
        RoundTrip.Begin(state, RoundTrip.At(path, 0, Width, Height));
        var result = new List<(int, int)> { (state.OldX, state.MoveToX) };
        for (int i = 0; i < steps; i++)
        {
            RoundTrip.GoOnIn3D(state, path, Width, Height);
            result.Add((state.OldX, state.MoveToX));
        }

        return result;
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(255, 255)]
    [InlineData(21, 5)]
    [InlineData(5, 31)]
    [InlineData(9, 0)]
    public void ATripEndsWithAnEmptyEntryOrOneOutsideOfTheMap(byte x, byte y)
    {
        var path = Path((1, 5), (3, 5), (20, 30), (x, y), (7, 7), (8, 8));
        Assert.Equal([(1, 1), (1, 3), (3, 20), (1, 3), (3, 20), (1, 3)], Walk(path, 5)); // The jump back takes no time
    }

    /// <summary>Two people of map 157 begin with an empty entry. They are nowhere during the first step, and go on from the second entry</summary>
    [Fact]
    public void ATripCanBeginNowhere() =>
        Assert.Equal([(0, 0), (0, 4), (4, 5), (5, 6), (0, 4), (4, 5)], Walk(Path((255, 255), (4, 1), (5, 1), (6, 1)), 5));

    [Fact]
    public void AfterTheLastEntryOfAFullPlanComesTheFirst()
    {
        var path = Enumerable.Range(0, MapNpc.WaypointCount).Select(i => new NpcWaypoint((byte)(1 + i % 20), 1)).ToArray();
        var state = new NpcState { WaypointIndex = MapNpc.WaypointCount - 1 };
        RoundTrip.GoOnIn3D(state, path, Width, Height);
        Assert.Equal((12, 1, 0), (state.OldX, state.MoveToX, state.WaypointIndex));
    }
}
