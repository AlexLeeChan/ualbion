using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Game.Entities.Map3D;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>What the party notes on its map, and how the map is laid out</summary>
public class AutomapTests
{
    // Draws what is known. '#' = wall, ' ' = floor, '.' = unknown, 'P' = party
    static string Look(string[] map, int octant)
    {
        int height = map.Length, width = map[0].Length;
        bool isInside(int x, int y) => x >= 0 && y >= 0 && x < width && y < height;
        bool isWall(int x, int y)
        {
            Assert.True(isInside(x, y), "Nobody may ask for fields outside of the map");
            return map[y][x] == '#';
        }

        int py = Array.FindIndex(map, r => r.Contains('P')), px = map[py].IndexOf('P');
        var known = Exploration.Look(px, py, octant, isWall, isInside).ToHashSet();
        return string.Join("\n", Enumerable.Range(0, height).Select(y => string.Concat(Enumerable.Range(0, width).Select(x => known.Contains((x, y)) ? map[y][x] : '.'))));
    }

    static string Lines(params string[] lines) => string.Join("\n", lines);

    [Fact]
    public void TheViewWidensToARightAngleBothWays() => Assert.Equal(
        Lines(
            "         ",
            "         ",
            ".       .",
            "..     ..",
            "... P ...",
            ".... ....",
            "........."),
        Look([
            "         ",
            "         ",
            "         ",
            "         ",
            "    P    ",
            "         ",
            "         "], 0));

    [Fact]
    public void AlongADiagonalItIsAQuarter() => Assert.Equal(
        Lines(
            ".     ",
            ". P   ",
            ".     ",
            ".     "),
        Look([
            "      ",
            "  P   ",
            "      ",
            "      "], 3));

    [Fact]
    public void NothingIsSeenThroughWallsOrPastTheirCorners() => Assert.Equal(
        Lines(
            "       ",
            " ## ## ",
            "##   ##",
            "..# #..",
            "..#P#..",
            "... ..."),
        Look([
            "       ",
            " ## ## ",
            "##   ##",
            " ## ## ",
            "  #P#  ",
            "       "], 0));

    [Fact]
    public void TheCornerOfARoomStaysUnknown()
    {
        // The wall in the corner touches no field of the room with one of its sides
        var known = Look([
            "####",
            "#  #",
            "#  #",
            "# P#",
            "#  #"], 0).Split('\n');
        Assert.Equal('.', known[0][0]);
        Assert.Equal('#', known[0][1]);
        Assert.Equal('#', known[1][0]);
    }

    [Theory]
    [InlineData(4, 10)] // To the south
    [InlineData(0, 9)] // The original is short of one field to the north and to the west
    public void ItReachesTenFieldsFromTheOneBehind(int octant, int expected)
    {
        var known = Exploration.Look(50, 50, octant, (_, _) => false, (_, _) => true).ToList();
        int behind = octant == 0 ? 51 : 49;
        Assert.Equal(expected, known.Max(f => Math.Abs(f.Y - behind)));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(MathF.PI / 2, 6)] // The yaw grows counter-clockwise, so that's west
    [InlineData(-MathF.PI / 2, 2)]
    [InlineData(MathF.PI, 4)]
    [InlineData(MathF.Tau - 0.3f, 0)]
    [InlineData(-MathF.PI / 4, 1)]
    public void EighthsOfTheCompass(float yaw, int expected) => Assert.Equal(expected, Exploration.Octant(yaw));

    [Theory]
    [InlineData(20, 10, 48, 24)] // As large as the screen
    [InlineData(40, 16, 48, 24)]
    [InlineData(41, 17, 52, 28)]
    [InlineData(90, 70, 100, 80)]
    [InlineData(50, 50, 64, 60)] // Never a square
    public void TheParchmentHasAnEdgeOfFourFields(int mapWidth, int mapHeight, int width, int height)
    {
        var map = new AutomapPicture(mapWidth, mapHeight, 1);
        Assert.Equal((width, height), (map.Width, map.Height));
    }

    [Fact]
    public void ThePartyIsInTheMiddleUnlessItIsAtTheEdge()
    {
        var map = new AutomapPicture(90, 70, 110);
        Assert.Equal((0, 0), map.CentreOn(1, 1));
        Assert.Equal((100 * 8 - 360, 80 * 8 - 192), map.CentreOn(90, 70));
        Assert.Equal(((5 + 44 - 22) * 8, (5 + 34 - 12) * 8), map.CentreOn(45, 35));
    }

    // 1 pixel = number of the picture, so that one can see what is where
    static uint[] Draw(AutomapPicture map, (int, int, int?)? party = null, int time = 0)
    {
        var result = new uint[map.Width * 8 * map.Height * 8];
        map.Draw(result, map.Width * 8, map.Height * 8, (0, 0), (number, _, _) => (uint)number + 1000, new Dictionary<int, uint[]> { [3] = Enumerable.Repeat(7u, 64).ToArray() }, party, time);
        return result;
    }

    [Fact]
    public void FloorsWallsAndSymbolsAreWhereTheyBelong()
    {
        var map = new AutomapPicture(40, 16, 1); // The first field is 4 fields from the corner
        map.SetFloor(1, 1, 3);
        map.SetWall(2, 1, 5);
        map.SetSymbol(1, 16, AutomapSymbol.ClosedChest);
        var picture = Draw(map, (40, 1, 2));
        uint at(int x, int y) => picture[y * map.Width * 8 + x];

        Assert.Equal(7u, at(4 * 8, 4 * 8));
        Assert.Equal(7u, at(5 * 8 - 1, 5 * 8 - 1));
        Assert.Equal(1000u + 560 + 5, at(5 * 8, 4 * 8));
        // Symbols reach up into the field above and to the right
        const uint chest = 1000 + 576 + 7 * 4 + 4; // Behind seven moving symbols and four others
        Assert.Equal(chest, at(4 * 8, 18 * 8));
        Assert.Equal(chest, at(6 * 8 - 1, 20 * 8 - 1));
        Assert.NotEqual(chest, at(4 * 8, 18 * 8 - 1));
        // The party is four fields high. With a compass its hat becomes an arrow
        const uint foot = 1000 + 576 + 46 + 1;
        Assert.Equal(foot, at(43 * 8, 4 * 8));
        Assert.Equal(foot + 1 + 2, at(43 * 8, 1 * 8));
        Assert.Equal(foot - 1, Draw(map, (40, 1, null))[1 * 8 * map.Width * 8 + 43 * 8]);
    }

    [Fact]
    public void TheLastSymbolOfAFieldWins()
    {
        var map = new AutomapPicture(40, 16, 1);
        map.SetSymbol(5, 5, AutomapSymbol.ClosedDoor);
        map.SetSymbol(5, 5, AutomapSymbol.GotoPoint);
        map.SetSymbol(5, 5, AutomapSymbol.None);
        map.SetSymbol(5, 5, (AutomapSymbol)77);
        int x = (4 + 4) * 8, y = (4 + 4) * 8;
        Assert.Equal((AutomapSymbol.GotoPoint, 5, 5), map.Find(x, y));
        Assert.Equal((AutomapSymbol.GotoPoint, 5, 5), map.Find(x + 15, y - 1)); // Its upper right part
        Assert.Equal(AutomapSymbol.None, map.Find(x + 16, y).Symbol);
        Assert.Equal(AutomapSymbol.None, map.Find(0, 0).Symbol);
    }

    [Fact]
    public void TheSameMapAlwaysHasTheSamePaper()
    {
        Assert.Equal(Draw(new AutomapPicture(30, 10, 155)), Draw(new AutomapPicture(30, 10, 155)));
        Assert.NotEqual(Draw(new AutomapPicture(30, 10, 155)), Draw(new AutomapPicture(30, 10, 156)));
    }

    [Fact]
    public void EveryFieldOfTheParchmentIsCovered()
    {
        foreach (var (w, h) in new[] { (20, 10), (41, 17), (90, 70) })
        {
            // Each picture of the corners and edges belongs to one place, only the first one of the upper left corner is number 0
            var picture = Draw(new AutomapPicture(w, h, 3));
            Assert.Equal(64, picture.Count(p => p == 1000));
        }
    }
}
