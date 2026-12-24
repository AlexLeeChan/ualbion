using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// The exits that take a part of their goal from the party: relative ones, and those with a 0. They are most of the
/// borders outdoors. The original counts from the square that the party has just entered.
/// </summary>
[Collection(GameDataCollection.Name)]
public class MapExitTests(ITestOutputHelper output)
{
    /// <summary>One step onto a square with such an exit, and the goal in the original</summary>
    sealed record Way(MapId Map, int X, int Y, int Dx, int Dy, TeleportEvent Exit)
    {
        public (MapId Map, int X, int Y) Goal => GetGoal(Exit, Map, X, Y);
        public override string ToString() => $"{Map} {X},{Y} walking {Dx},{Dy}: {Exit}";
    }

    // Written down once more on purpose: this is what the original does, whatever the remake makes of it
    static (MapId Map, int X, int Y) GetGoal(TeleportEvent e, MapId map, int x, int y) => (
        e.MapId.IsNone ? map : e.MapId,
        e.Unk5 is 8 or 10 ? x + (sbyte)e.X : e.X == 0 ? x : e.X,
        e.Unk5 is 9 or 10 ? y + (sbyte)e.Y : e.Y == 0 ? y : e.Y);

    /// <summary>A map as it is at the start of the game</summary>
    sealed class Ground
    {
        public LogicalMap2D Map { get; }
        readonly Collider2D _collider;
        public Ground(IAssetManager assets, MapData2D data)
        {
            Map = new LogicalMap2D(assets, data, new MapChangeCollection(), new MapChangeCollection());
            _collider = new Collider2D(new Ground2D(Map, assets.LoadTileGraphics(Map.TileData.Id.ToTilesetGfx()), null));
        }

        public bool Contains(int x, int y) => x >= 1 && y >= 1 && x < Map.Width && y < Map.Height;
        public bool IsOpen(int x, int y, int dx, int dy) => Contains(x, y) && Contains(x + dx, y + dy) && !_collider.IsOccupied(x, y, x + dx, y + dy);

        /// <summary>The first event that starts when somebody steps on a square</summary>
        public IEventNode GetNormalEvent(int x, int y) =>
            Contains(x, y) && Map.GetOffsetZone(x, y) is { } zone && (zone.Trigger & TriggerTypes.Normal) != 0 ? zone.Node : null;
    }

    static readonly (int X, int Y)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];
    readonly Dictionary<MapId, Ground> _grounds = [];

    Ground GetGround(IAssetManager assets, MapId id)
    {
        if (!_grounds.TryGetValue(id, out var ground))
            _grounds[id] = ground = assets.LoadMap(id) is MapData2D data ? new Ground(assets, data) : null;
        return ground;
    }

    static bool IsOpenEnded(TeleportEvent e) => e.ExitType != MapExitType.EndSequence && (e.X == 0 || e.Y == 0 || e.Unk5 is 8 or 9 or 10);

    // Whatever the chain asks on the way, every exit in it counts
    static IEnumerable<TeleportEvent> GetExits(IEventNode first)
    {
        var seen = new HashSet<IEventNode>();
        var open = new Stack<IEventNode>([first]);
        while (open.TryPop(out var node))
        {
            if (node == null || !seen.Add(node))
                continue;
            if (node.Event is TeleportEvent e)
                yield return e;
            open.Push(node.Next);
            if (node is IBranchNode branch)
                open.Push(branch.NextIfFalse);
        }
    }

    List<Way> GetWays(IAssetManager assets)
    {
        var ways = new List<Way>();
        foreach (MapId id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
        {
            if (GetGround(assets, id) is not { } ground)
                continue;

            for (int y = 0; y < ground.Map.Height; y++)
                for (int x = 0; x < ground.Map.Width; x++)
                    foreach (var exit in GetExits(ground.GetNormalEvent(x, y)).Where(IsOpenEnded))
                        foreach (var (dx, dy) in Sides)
                            if (ground.IsOpen(x - dx, y - dy, dx, dy))
                                ways.Add(new Way(id, x, y, dx, dy, exit));
        }

        return ways;
    }

    static void Do(HeadlessGame game, string text) => game.Exchange.Raise(Event.Parse(text, out var error) ?? throw new FormatException(error), null);

    static HeadlessGame Start()
    {
        var game = new HeadlessGame(true);
        Do(game, "new_game Map.TorontoBegin 31 76");
        game.Run(1);
        ReadOn(game);
        return game;
    }

    // Nobody walks behind a text, e.g. Tom's dream
    static void ReadOn(HeadlessGame game)
    {
        var clock = game.Exchange.Resolve<IClock>();
        var events = game.Exchange.Resolve<IEventManager>();
        game.Finish(() => clock.IsRunning && events.Contexts.Count == 0, "texts on arrival");
    }

    /// <summary>Asks for the goal in the moment in which the party enters the square, and lets nothing happen there</summary>
    sealed class Asker : Component
    {
        public TeleportEvent Exit { get; set; }
        public (int X, int Y)? Entered { get; private set; }
        public (MapId Map, int X, int Y) Goal { get; private set; }
        public Direction Direction { get; private set; }
        public Direction Looking { get; private set; }
        public Asker() => On<PlayerEnteredTileEvent>(e =>
        {
            var map = Resolve<IMapManager>().Current;
            Entered = (e.X, e.Y);
            (var id, int x, int y, Direction) = MapManager.GetGoal(Exit, map);
            (Goal, Looking) = ((id, x, y), map.PartyDirection);
        });
        public void Forget() => Entered = null;
    }

    [GameDataFact]
    public void EveryOpenExitLeadsToTheGoalOfTheOriginalTest()
    {
        var game = Start();
        var assets = game.Assets;
        var ways = GetWays(assets);
        output.WriteLine($"{ways.Count} ways onto {ways.Select(x => (x.Map, x.X, x.Y)).Distinct().Count()} squares of {ways.Select(x => x.Map).Distinct().Count()} maps");
        Assert.True(ways.Count > 10000, $"Only {ways.Count} ways");

        var asker = new Asker();
        game.Exchange.Attach(asker);
        var wrong = new List<string>();
        foreach (var map in ways.GroupBy(x => x.Map))
        {
            var data = (BaseMapData)assets.LoadMap(map.Key);
            for (int i = 0; i < Math.Min(data.Chains.Count, 256); i++)
                game.Exchange.Raise(new EventChainOffEvent(SwitchOperation.Set, (byte)i, map.Key), null);
            Do(game, $"load_map {map.Key}");
            foreach (var way in map)
            {
                asker.Exit = way.Exit;
                Do(game, $"party_jump {way.X - way.Dx} {way.Y - way.Dy}");
                Do(game, $"party_turn {Walk2D.DirectionOf(way.Dx, way.Dy)}"); // Turning round sets off events as well
                asker.Forget();
                game.Exchange.Raise(new StartClockEvent(), null); // Texts don't stop anybody here: this is about the squares only
                for (int i = 0; i < 4 && asker.Entered == null; i++)
                {
                    game.Exchange.Raise(new StartClockEvent(), null); // The player only steers while the time runs
                    game.Exchange.Raise(new PartyMoveEvent(way.Dx, way.Dy), null);
                    game.Exchange.Raise(new FastClockEvent(1), null);
                }

                if (asker.Entered != (way.X, way.Y) || asker.Goal != way.Goal || asker.Looking == Direction.Unchanged ||
                    asker.Direction != (way.Exit.Direction == Direction.Unchanged ? asker.Looking : way.Exit.Direction))
                    wrong.Add($"{way}: {asker.Goal} {asker.Direction} instead of {way.Goal}, entered {asker.Entered} looking {asker.Looking}");
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of {ways.Count}: {string.Join("; ", wrong.Take(5))}");
    }

    /// <summary>All squares that can be reached from here, also over the exits of the maps, up to a limit</summary>
    HashSet<(MapId Map, int X, int Y)> GetReachable(IAssetManager assets, IEnumerable<(MapId Map, int X, int Y)> starts, int limit = int.MaxValue)
    {
        var seen = new HashSet<(MapId, int, int)>(starts);
        var open = new Queue<(MapId Map, int X, int Y)>(seen);
        while (seen.Count < limit && open.TryDequeue(out var at))
        {
            if (GetGround(assets, at.Map) is not { } ground)
                continue;

            var first = ground.GetNormalEvent(at.X, at.Y);
            foreach (var exit in GetExits(first))
                if (seen.Add(GetGoal(exit, at.Map, at.X, at.Y)))
                    open.Enqueue(GetGoal(exit, at.Map, at.X, at.Y));

            if (first?.Event is TeleportEvent) // Nobody walks on from here
                continue;

            foreach (var (dx, dy) in Sides)
                if (ground.IsOpen(at.X, at.Y, dx, dy) && seen.Add((at.Map, at.X + dx, at.Y + dy)))
                    open.Enqueue((at.Map, at.X + dx, at.Y + dy));
        }

        return seen;
    }

    /// <summary>Where the party stands in the end: some goals are the exit to a third map</summary>
    (MapId Map, int X, int Y) Follow(IAssetManager assets, (MapId Map, int X, int Y) goal)
    {
        for (int i = 0; i < 5; i++)
        {
            if (GetGround(assets, goal.Map)?.GetNormalEvent(goal.X, goal.Y)?.Event is not TeleportEvent next)
                return goal;
            goal = GetGoal(next, goal.Map, goal.X, goal.Y);
        }

        throw new InvalidOperationException($"No end at {goal}");
    }

    [GameDataFact]
    public void EveryArrivalHasAWayOutTest()
    {
        const int enough = 200;
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        int CountFrom((MapId, int, int) start) => GetReachable(assets, [start], enough).Count;

        // Where the party can be at all: everything around the fixed goals of doors and stories, and what follows from there
        var starts = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map)
            .Select(x => assets.LoadMap(x))
            .OfType<BaseMapData>()
            .SelectMany(x => x.Events.Select(y => y.Event).OfType<TeleportEvent>().Where(y => !IsOpenEnded(y)).Select(y => GetGoal(y, x.Id, 0, 0)))
            .Where(x => GetGround(assets, x.Map)?.Contains(x.X, x.Y) == true);
        var places = GetReachable(assets, starts);

        var all = GetWays(assets);
        var ways = all.Where(x => places.Contains((x.Map, x.X - x.Dx, x.Y - x.Dy)) &&
            GetGround(assets, x.Map).GetNormalEvent(x.X - x.Dx, x.Y - x.Dy)?.Event is not TeleportEvent).ToList();
        var goals = ways.GroupBy(x => x.Goal).ToList();
        output.WriteLine($"{ways.Count} of {all.Count} ways can be walked, to {goals.Count} goals; {goals.Count(x => Follow(assets, x.Key) != x.Key)} of them lead on");
        Assert.True(ways.Count > 3000, $"Only {ways.Count} ways");

        var closed = goals
            .Select(x => (Goal: x.Key, Count: CountFrom(Follow(assets, x.Key)), First: x.First()))
            .Where(x => x.Count < enough)
            .Select(x => $"{x.Goal} reaches {x.Count}, from {x.First}")
            .ToList();
        Assert.True(closed.Count == 0, string.Join("; ", closed));

        // One square beside it there is none: this is where the party ended when it was counted from the square it left
        Assert.Contains(ways, x => (x.Map, x.X, x.Y, x.Dx, x.Dy) == (Base.Map.Maini, 124, 140, 1, 1));
        Assert.Equal(3, CountFrom((Base.Map.Maini3, 123, 2)));
    }

    [GameDataFact]
    public void WalkingOverABorderTest()
    {
        // Through the whole game: the step, the chain, the other map, its events. One way for each exit, side and kind of goal
        var game = Start();
        var assets = game.Assets;
        var ways = GetWays(assets)
            .Where(x => GetGround(assets, x.Map).GetNormalEvent(x.X, x.Y).Event == x.Exit) // Without any condition
            .GroupBy(x => (x.Map, x.Exit.ToString(), x.Dx, x.Dy, Follow(assets, x.Goal) == x.Goal))
            .Select(x => x.First())
            .Prepend(new Way(Base.Map.Maini, 124, 140, 1, 1, (TeleportEvent)GetGround(assets, Base.Map.Maini).GetNormalEvent(124, 140).Event))
            .ToList();

        var maps = game.Exchange.Resolve<IMapManager>();
        var wrong = new List<string>();
        foreach (var way in ways)
        {
            Do(game, $"load_map {way.Map}");
            ReadOn(game);
            Do(game, $"party_jump {way.X - way.Dx} {way.Y - way.Dy}");
            Do(game, $"party_turn {Walk2D.DirectionOf(way.Dx, way.Dy)}"); // Turning round sets off events as well
            var start = maps.Current;
            var looking = Direction.Unchanged;
            for (int i = 0; i < 4 && maps.Current == start; i++)
            {
                game.Exchange.Raise(new StartClockEvent(), null); // The player only steers while the time runs
                game.Exchange.Raise(new PartyMoveEvent(way.Dx, way.Dy), null);
                game.Exchange.Raise(new FastClockEvent(1), null);
                looking = start.PartyDirection;
            }

            game.Run(0.2f);
            var at = (maps.Current.MapId, maps.Current.PartyPosition.X, maps.Current.PartyPosition.Y);
            var goal = Follow(assets, way.Goal);
            var direction = way.Exit.Direction == Direction.Unchanged ? looking : way.Exit.Direction;
            if (at != goal || goal == way.Goal && maps.Current.PartyDirection != direction)
                wrong.Add($"{way}: {at} {maps.Current.PartyDirection} instead of {goal} {direction}");
        }

        output.WriteLine($"{ways.Count} walks, {ways.Count(x => Follow(assets, x.Goal) != x.Goal)} of them over two borders");
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {ways.Count}: {string.Join("; ", wrong.Take(5))}");
        Assert.Equal(((MapId)Base.Map.Maini3, 124, 2), ways[0].Goal);
    }
}
