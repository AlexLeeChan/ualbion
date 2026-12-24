using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map2D;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>
/// Turning, walking and going around things on 2D maps, with the rules of 2D_COLL.C. Maps are drawn with one character for every
/// square, the upper left one is 1,1:
/// @ the start, # solid, P somebody else, 0 to f closed sides (1 north, 2 east, 4 south, 8 west), &gt; a chair that looks to the east,
/// [ ] the halves of a chair that looks to the south, ~ solid for those on foot only, ^ solid but one can pass behind it,
/// _ solid but its lower corners are free
/// </summary>
public class Walk2DTests
{
    sealed class TestGround : IGround2D
    {
        readonly string[] _rows;
        public TestGround(string map, bool isLarge)
        {
            _rows = map.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
            HasLargeFigures = isLarge;
        }

        public int Width => _rows[0].Length + 1;
        public int Height => _rows.Length + 1;
        public bool HasLargeFigures { get; }
        char At(int x, int y) => x < 1 || y < 1 || x >= Width || y >= Height ? '#' : _rows[y - 1][x - 1];
        public (int X, int Y) Start => Find('@').Single();
        IEnumerable<(int, int)> Find(char c) => from y in Enumerable.Range(1, Height - 1) from x in Enumerable.Range(1, Width - 1) where At(x, y) == c select (x, y);
        static TileFlags Posture(SitMode mode) => TileData.FromRaw(0) is var t && (t.SitMode = mode) == mode ? t.RawFlags : 0;

        public TileFlags GetFlags(int x, int y) => At(x, y) switch
        {
            '#' or '^' or '_' => TileFlags.Solid,
            '~' => TileFlags.Solid,
            '%' => TileFlags.Unk12, // Solid for those who aren't on foot
            '>' => Posture(SitMode.East),
            '[' => Posture(SitMode.SouthLeft),
            ']' => Posture(SitMode.SouthRight),
            '@' or 'P' or '.' => 0,
            var c => (TileFlags)(Convert.ToInt32(c.ToString(), 16) * (int)TileFlags.CollTop)
        };

        public bool IsSomebodyAt(int x, int y, IMovementState except) => At(x, y) == 'P';
        public bool CanPassBehind(int x, int y) => At(x, y) == '^';
        public bool CanPassInFront(int x, int y, bool isRightCorner) => At(x, y) == '_';
    }

    sealed class Somebody(bool avoidsChairs) : IMovementState
    {
        public AssetId Id => AssetId.None;
        public bool IgnoresObstacles => false;
        public int TravelMode { get; init; }
        public bool AvoidsChairs => avoidsChairs;
        public ushort X { get; set; }
        public ushort Y { get; set; }
        public ushort MoveToX { get; set; }
        public ushort MoveToY { get; set; }
        public float PixelX { get; set; }
        public float PixelY { get; set; }
        public int StartTick { get; set; }
        public int MovementTick { get; set; }
        public Direction FacingDirection { get; set; }
        public bool HasTarget { get; set; }
        public int Pause { get; set; }
        public Direction SlideDirection { get; set; } = Direction.Unchanged;
        public Direction WayBack { get; set; } = Direction.Unchanged;
        public SitMode Posture { get; set; }
    }

    static (int, int) Parse(string direction) => (
        (direction.Contains('E') ? 1 : 0) - (direction.Contains('W') ? 1 : 0),
        (direction.Contains('S') ? 1 : 0) - (direction.Contains('N') ? 1 : 0));

    /// <summary>Where somebody goes who wants to go to these directions, "-" when he is stuck and "turn S" when he only turns</summary>
    static string Walk(string map, bool isLarge, string wishes, Direction facing = Direction.Unchanged, bool avoidsChairs = true, int travelMode = 0) =>
        Walk(map, isLarge, wishes, out _, facing, avoidsChairs, travelMode);

    static string Walk(string map, bool isLarge, string wishes, out Somebody walker, Direction facing = Direction.Unchanged, bool avoidsChairs = true, int travelMode = 0)
    {
        var ground = new TestGround(map, isLarge);
        var orders = wishes.Split(' ').Select(Parse).ToList();
        walker = new Somebody(avoidsChairs) { X = (ushort)ground.Start.X, Y = (ushort)ground.Start.Y, TravelMode = travelMode };
        walker.FacingDirection = facing != Direction.Unchanged ? facing : Walk2D.DirectionOf(orders[0].Item1, orders[0].Item2);
        var result = new List<string>();
        foreach (var (dx, dy) in orders)
        {
            var old = (walker.X, walker.Y);
            var step = Walk2D.Try(ground, walker, dx, dy);
            walker.X = (ushort)(walker.X + step.Dx);
            walker.Y = (ushort)(walker.Y + step.Dy);
            var (goneX, goneY) = (walker.X - old.X, walker.Y - old.Y);
            result.Add(!step.IsPossible ? "-"
                : goneX == 0 && goneY == 0 ? $"turn {walker.FacingDirection.ToString()[0]}"
                : (goneY < 0 ? "N" : goneY > 0 ? "S" : "") + (goneX < 0 ? "W" : goneX > 0 ? "E" : ""));
        }

        return string.Join(" ", result);
    }

    const string Open = """
        .........
        .........
        .........
        .........
        ....@....
        .........
        .........
        .........
        .........
        """;

    /// <summary>A quarter turn first, half a turn takes two</summary>
    [Theory]
    [InlineData(Direction.North, "E E", "turn E E")]
    [InlineData(Direction.North, "S S S", "turn E turn S S")]
    [InlineData(Direction.South, "N N N", "turn E turn N N")]
    [InlineData(Direction.East, "W W W", "turn S turn W W")]
    [InlineData(Direction.West, "E E E", "turn S turn E E")]
    [InlineData(Direction.North, "NE NW N", "NE NW N")] // Nobody turns for a diagonal way that begins on the side where he looks
    [InlineData(Direction.East, "NE SE E", "NE SE E")]
    [InlineData(Direction.North, "SE SE", "turn E SE")]
    [InlineData(Direction.North, "SW SW", "turn W SW")]
    [InlineData(Direction.South, "NE NE", "turn E NE")]
    [InlineData(Direction.West, "NE NE", "turn N NE")]
    public void TurnsBeforeItWalks(Direction facing, string wishes, string way)
    {
        Assert.Equal(way, Walk(Open, false, wishes, facing));
        Assert.Equal(way, Walk(Open, true, wishes, facing));
    }

    [Theory]
    // Aside until the way is free. To the west or north if that is open, otherwise to the other side
    [InlineData("N N N", "W N N", """
        .....
        ..#..
        ..@..
        """)]
    [InlineData("N N N", "E N N", """
        .....
        .##..
        ..@..
        """)]
    [InlineData("E E E", "N E E", """
        .....
        .@#..
        .....
        """)]
    [InlineData("E E E", "S E E", """
        ..#..
        .@#..
        .....
        """)]
    // Three closed squares in front stop him
    [InlineData("N N", "- -", """
        .###.
        ..@..
        """)]
    // The next thing on his way stops him
    [InlineData("N N N", "W N -", """
        #####
        #.##.
        #.@..
        """)]
    // Somebody is like something, in front as well as on the way aside
    [InlineData("N N N", "W N N", """
        .....
        ..P..
        ..@..
        """)]
    [InlineData("N N", "E N", """
        .....
        ..#..
        .P@..
        """)]
    public void GoesAroundThings(string wishes, string way, string map) => Assert.Equal(way, Walk(map, false, wishes));

    /// <summary>With the second step to the same side he looks there, so he has to turn when he wants to go on</summary>
    [Fact]
    public void LooksWhereItSlides()
    {
        const string map = """
            #####.
            .@....
            """;
        Assert.Equal("E", Walk(map, false, "NE", out var walker, Direction.North));
        Assert.Equal(Direction.North, walker.FacingDirection);
        Assert.Equal("E E", Walk(map, false, "NE NE", out walker, Direction.North));
        Assert.Equal(Direction.East, walker.FacingDirection);
        Assert.Equal("E E E E turn N N", Walk(map, false, "NE NE NE NE N N", Direction.North));
    }

    /// <summary>As long as he goes around something he never takes the way back</summary>
    [Fact]
    public void DoesntGoBack()
    {
        const string map = """
            .....
            ..#..
            ..@..
            """;
        var ground = new TestGround(map, false);
        Assert.Equal("W", Walk(map, false, "N")); // The west comes first
        var walker = new Somebody(true) { X = 3, Y = 3, FacingDirection = Direction.North, SlideDirection = Direction.East };
        Assert.Equal((1, 0), Walk2D.Try(ground, walker, 0, -1) is var step ? (step.Dx, step.Dy) : default);

        // To the east there is somebody
        ground = new TestGround(map.Replace("..@..", "..@P."), false);
        walker = new Somebody(true) { X = 3, Y = 3, FacingDirection = Direction.North, SlideDirection = Direction.East };
        Assert.False(Walk2D.Try(ground, walker, 0, -1).IsPossible);
    }

    [Theory]
    // Diagonally: along the wall
    [InlineData("NE NE", "E E", """
        .....
        #####
        .@...
        """)]
    [InlineData("NE NE", "N N", """
        ..#..
        ..#..
        ..#..
        .@#..
        """)]
    [InlineData("NE", "-", """
        .##..
        .@#..
        """)]
    // Between two things that touch with their corners there is no way
    [InlineData("NE", "-", """
        .#...
        .@#..
        """)]
    // Around a single corner to the side where he doesn't look
    [InlineData("NE", "E", """
        .....
        ..#..
        .@...
        """)]
    // One closed side of the goal isn't enough to keep him out, two are. The remake had taken one for enough
    [InlineData("NE", "NE", """
        ..4..
        .@...
        """)]
    [InlineData("NE", "NE", """
        ..8..
        .@...
        """)]
    [InlineData("NE", "E", """
        ..c..
        .@...
        """)]
    public void GoesDiagonally(string wishes, string way, string map) => Assert.Equal(way, Walk(map, false, wishes, Direction.North));

    /// <summary>Large figures need two squares, the one of the start and the next one to the east</summary>
    [Theory]
    [InlineData("N N N", "E N N", """
        .......
        ...#...
        ...@...
        """)]
    [InlineData("N N N", "E N N", """
        .......
        .##....
        ..@....
        """)]
    [InlineData("N N", "E N", """
        .......
        ..#....
        ..@....
        """)]
    [InlineData("N", "-", """
        .......
        ..##...
        ..@....
        """)] // Both feet, and nothing beside them says where to go
    [InlineData("N N N N", "E E turn N N", """
        ........
        .###....
        ..@.....
        """)]
    [InlineData("E E", "E -", """
        #######
        .@..#..
        #######
        """)] // The foot in front counts
    [InlineData("W W", "W -", """
        #######
        #.@....
        #######
        """)]
    public void LargeFiguresNeedTwoSquares(string wishes, string way, string map) => Assert.Equal(way, Walk(map, true, wishes));

    /// <summary>A railing between the two squares stops large figures, although both of them are open</summary>
    [Fact]
    public void LargeFiguresDontStraddle()
    {
        const string map = """
            ..2......
            ..2......
            ..@......
            """;
        Assert.Equal("W N N", Walk(map, true, "N N N"));
        Assert.Equal("N N", Walk(map, false, "N N"));
    }

    [Theory]
    [InlineData("NE", "NE", """
        .....
        .@...
        """)]
    [InlineData("NW", "NW", """
        .....
        ..@..
        """)]
    // One foot can't go on: along the wall
    [InlineData("NE", "E", """
        ..#...
        .@....
        """)]
    [InlineData("NE", "N", """
        ...#.
        .@.#.
        """)]
    // A thing beside the feet is in the way ...
    [InlineData("NE", "N", """
        .....
        .@.#.
        """)]
    [InlineData("NE", "E", """
        .#...
        .@...
        """)]
    // ... but not when one can pass behind it or in front of it
    [InlineData("NE", "NE", """
        .....
        .@.^.
        """)]
    [InlineData("NE", "NE", """
        ._...
        .@...
        """)]
    [InlineData("SE", "SE", """
        .@._.
        .....
        """)]
    [InlineData("SE", "SE", """
        .@...
        .^...
        """)]
    [InlineData("NE", "N", """
        .....
        .@._.
        """)]
    [InlineData("NW", "NW", """
        ..._.
        .^@..
        """)]
    public void LargeFiguresGoDiagonally(string wishes, string way, string map) => Assert.Equal(way, Walk(map, true, wishes, wishes[0] == 'N' ? Direction.North : Direction.South));

    /// <summary>The party doesn't sit down in the original, and hunters don't either. Others do, and get up again</summary>
    [Fact]
    public void ChairsCatchOthers()
    {
        const string map = """
            ........
            .@.>....
            ........
            """;
        Assert.Equal("N", Walk(map, true, "E", Direction.East));
        Assert.Equal("E", Walk(map, true, "E", out var sitting, Direction.East, false));
        Assert.Equal((4, 2), (sitting.X, sitting.Y)); // Two squares at once, onto the chair
        Assert.Equal(SitMode.East, sitting.Posture);
        Assert.Equal("E E E", Walk(map, true, "E E E", out var walker, Direction.East, false));
        Assert.Equal(SitMode.None, walker.Posture);
        Assert.Equal((7, 2), (walker.X, walker.Y)); // Getting up takes one step more
    }

    [Theory]
    [InlineData("E", 4)] // The right foot touches the left half
    [InlineData("SE", 4)]
    public void ChairsHaveTwoHalves(string wish, int seat)
    {
        const string map = """
            ........
            ..@[]...
            ...[]...
            ........
            """;
        Walk(map, true, wish, out var walker, Direction.East, false);
        Assert.Equal(seat, walker.X);
        Assert.Equal(SitMode.SouthLeft, walker.Posture);
    }

    /// <summary>Those who aren't on foot have marks of their own on the squares. Something that flies isn't stopped by water</summary>
    [Fact]
    public void OthersHaveOtherObstacles()
    {
        const string map = """
            ###
            @~.
            ###
            """;
        Assert.Equal("-", Walk(map, false, "E"));
        Assert.Equal("E E", Walk(map, false, "E E", travelMode: 1));
        Assert.Equal("-", Walk(map.Replace('~', '%').Replace('#', '%'), false, "E", travelMode: 1));
    }

    [Fact]
    public void NobodyLeavesTheMap()
    {
        const string map = """
            ..
            @.
            """;
        Assert.Equal("- -", Walk(map, false, "W W"));
        Assert.Equal("- -", Walk(map, false, "S S"));
    }

    /// <summary>A step takes 12 ticks. After a turn one picture of the original goes by, so touching a key doesn't make the party walk</summary>
    [Fact]
    public void TakesItsTime()
    {
        AssetMapping.GlobalIsThreadLocal = true;
        AssetMapping.Global.RegisterAssetType(typeof(Base.PartyMember), AssetType.PartyMember);
        var ground = new TestGround(Open, false);
        var settings = new MovementSettings(LargeSpriteAnimations.Frames) { TicksPerTile = 12, TicksPerFrame = 9 };
        var party = new PlayerMovementState { X = 3, Y = 3, FacingDirection = Direction.North };
        var happened = new List<string>();
        void tick(int dx) => Movement2D.Update(party, settings, ground, dx, 0, (x, y) => happened.Add($"{x},{y}"));

        tick(1);
        Assert.Equal(Direction.East, party.FacingDirection);
        Assert.Equal(["3,3"], happened); // Events happen after a turn as well
        tick(1);
        tick(1);
        Assert.Equal((3 * 16, false), (party.PixelX, party.HasTarget));
        tick(1); // The third one is over
        Assert.Equal(["3,3", "4,3"], happened); // As soon as the step begins
        for (int i = 1; i < 12; i++)
        {
            Assert.Equal(16 * (3 + i / 12.0f), party.PixelX, 0.001f);
            Assert.Equal(3, party.X);
            tick(0);
        }

        Assert.Equal((4, false), (party.X, party.HasTarget));
    }

    /// <summary>A quarter with each picture, over the side where the other one is (Get_target_VD)</summary>
    [Theory]
    [InlineData(Direction.North, 0, -3, Direction.North)]
    [InlineData(Direction.North, 5, -3, Direction.East)]
    [InlineData(Direction.North, 3, -3, Direction.North)]
    [InlineData(Direction.North, -1, 3, Direction.West)] // To the south, over the west
    [InlineData(Direction.North, 1, 3, Direction.East)]
    [InlineData(Direction.East, -4, 1, Direction.South)]
    [InlineData(Direction.East, -4, 0, Direction.North)]
    [InlineData(Direction.South, -4, 0, Direction.West)]
    public void TurnsToSomebody(Direction now, int dx, int dy, Direction next) => Assert.Equal(next, Npc2D.TurnTowards(now, dx, dy));
}
