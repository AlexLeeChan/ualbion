using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// Balls of fire, blades and others on a round trip that doesn't depend on the time of day. They had the wrong rhythm, as
/// they didn't begin again when an event switched them off and on, and flew on through the walls at the end of their way.
/// </summary>
[Collection(GameDataCollection.Name)]
public class RoundTripTests(ITestOutputHelper output)
{
    const float SecondsPerStep = 2; // In 3D

    sealed class Watcher : Component
    {
        public int Steps { get; private set; }
        public List<int> Hits { get; } = []; // The step of each
        public Watcher()
        {
            On<StepElapsedEvent>(_ => Steps++);
            On<TrapEvent>(_ => Hits.Add(Steps));
        }
    }

    static (HeadlessGame Game, Watcher Watcher) Play(string start)
    {
        var game = new HeadlessGame(true);
        game.Do($"new_game {start}");
        var watcher = new Watcher();
        game.Exchange.Attach(watcher);
        game.Observer.Errors.Clear();
        return (game, watcher);
    }

    // Nobody dies, and texts are read at once
    static void Go(HeadlessGame game, float seconds, Action afterEveryPicture = null)
    {
        for (float t = 0; t < seconds; t += 1 / 30.0f)
        {
            var life = ((CharacterSheet)game.State.GetSheet(((PartyMemberId)Base.PartyMember.Tom).ToSheet())).Combat.LifePoints;
            (life.Max, life.Current) = (9000, 9000);
            game.Run(1 / 60.0f); // One picture
            game.Exchange.Raise(new DismissMessageEvent(), null);
            afterEveryPicture?.Invoke();
        }
    }

    // Until so many steps have begun. The clock can stand still for good when something goes wrong, e.g. in front of a chest
    static void GoSteps(HeadlessGame game, Watcher watcher, int count, Action afterEveryPicture = null)
    {
        int goal = watcher.Steps + count;
        for (int pictures = 0; watcher.Steps < goal; pictures++)
        {
            Assert.True(pictures < 1000, $"The clock stands still after {watcher.Steps} steps");
            Go(game, 0.03f, afterEveryPicture);
        }
    }

    static BaseMapData Data(HeadlessGame game) => (BaseMapData)game.Exchange.Resolve<IMapManager>().Current.MapData;
    static bool IsOnTrip(MapNpc npc) => !npc.Id.IsNone && npc.Movement == NpcMovement.Waypoints2;
    static Npc3D Person(HeadlessGame game, int number) => game.Exchange.Resolve<INpcBodies>().All.First(x => x.Number == number);

    // Up to the first entry that is empty or outside of the map. Two people of map 157 have an empty one at the beginning, that doesn't end the trip
    static List<NpcWaypoint> Trip(BaseMapData map, MapNpc npc)
    {
        bool isOnMap(NpcWaypoint p) => p is { X: > 0, Y: > 0 } && p.X < map.Width && p.Y < map.Height;
        return npc.Waypoints.Where((p, i) => i > 0 || isOnMap(p)).TakeWhile(isOnMap).ToList();
    }

    /// <summary>
    /// The party stands still. 29,32 and 30,32 are measured in the original: there a ball is sent back by the square 29,
    /// so it never gets to 30. On 28 it burns twice: when it comes, and with the step that begins while it is still there.
    /// </summary>
    [GameDataTheory]
    [InlineData(29, 32, 0.5)]
    [InlineData(30, 32, 0)]
    [InlineData(28, 32, 1)]
    [InlineData(27, 24, 0.5)]
    [InlineData(9, 38, 0.5)]
    public void BallsOfFireBurnAsOftenAsInTheOriginal(int x, int y, double hitsPerStep)
    {
        const int steps = 40;
        var (game, watcher) = Play($"Map.145 {x} {y}");
        Go(game, steps * SecondsPerStep);
        output.WriteLine($"{x},{y}: {watcher.Hits.Count} times in {watcher.Steps} steps: {string.Join(" ", watcher.Hits)}");
        Assert.InRange(watcher.Steps, steps - 1, steps + 1);
        Assert.InRange(watcher.Hits.Count, steps * hitsPerStep - 2, steps * hitsPerStep + 1);
        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>
    /// On map 157 three of them come to the ends of their ways at the same time, and the same chain sends each one back who sets it off. Measured in the
    /// original: all three begin again with every sixth step. Before, only the first one was ever sent back
    /// </summary>
    [GameDataFact]
    public void WhoeverSetsOffTheChainIsSentBack()
    {
        var (game, watcher) = Play("Map.157 33 16");
        var ways = new List<int>();
        int last = watcher.Steps;
        Go(game, 26 * SecondsPerStep, () =>
        {
            var entries = new[] { 17, 18, 19 }.Select(i => (int)game.State.Npcs[i].WaypointIndex).ToList();
            Assert.Single(entries.Distinct());
            if (watcher.Steps != last) // With the first picture of the step
                ways.Add(entries[0]);
            last = watcher.Steps;
        });

        Assert.Equal(Enumerable.Range(0, 24).Select(i => 1 + i % 6), ways.Take(24));
    }

    /// <summary>All of them that the data has on 3D maps, without the events of the squares: they are always between two entries of their plan</summary>
    [GameDataFact]
    public void NobodyLeavesHisWay()
    {
        var (game, _) = Play("Map.110 45 40");
        int count = 0, moving = 0, maps = 0;
        var problems = new List<string>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x).ToList())
        {
            if (game.Assets.LoadMap(id) is not MapData3D data || !data.Npcs.Any(IsOnTrip))
                continue;

            game.Do(new LoadMapEvent(id) { IsSavedGame = true });
            maps++;
            var trips = new Dictionary<int, List<NpcWaypoint>>();
            for (int i = 0; i < data.Npcs.Count; i++)
            {
                game.Do($"npc_{(IsOnTrip(data.Npcs[i]) ? "on" : "off")} {i}");
                if (IsOnTrip(data.Npcs[i]))
                    trips[i] = Trip(data, data.Npcs[i]);
            }

            var far = trips.ToDictionary(x => x.Key, _ => 0);
            Go(game, 26 * SecondsPerStep, () =>
            {
                if (game.Exchange.Resolve<IMapManager>().Current.MapId != id)
                    return;

                foreach (var (i, trip) in trips)
                {
                    var at = Person(game, i).Position;
                    if (at == Vector2.Zero)
                    {
                        if (trip.Count > 1 && trip[0] == data.Npcs[i].Waypoints[0])
                            problems.Add($"{id} {i} is nowhere");
                        continue;
                    }

                    int part = Enumerable.Range(0, Math.Max(trip.Count - 1, 0)).FirstOrDefault(k => IsBetween(trip[k], trip[k + 1], at), -1);
                    if (part < 0)
                        problems.Add(FormattableString.Invariant($"{id} {i} is at {at.X:F2}, {at.Y:F2}"));
                    far[i] = Math.Max(far[i], part);
                }
            });

            count += trips.Count;
            moving += trips.Count(x => x.Value.Count > 1);
        }

        output.WriteLine($"{count} on {maps} maps, {moving} have a way");
        Assert.True(problems.Count == 0, $"{problems.Count}: {string.Join(" | ", problems.Distinct().Take(20))}");
        Assert.Equal((52, 9), (count, maps));
    }

    static (int FromX, int FromY, int ToX, int ToY, int Entry) Way(NpcState x) => (x.OldX, x.OldY, x.MoveToX, x.MoveToY, x.WaypointIndex);

    /// <summary>
    /// The ambush of map 160: a monster that comes out of its hiding place opens the two gates before it and shuts them behind it, with plates that it
    /// walks over. Monsters set off nothing before, so all four of them stayed locked in
    /// </summary>
    [GameDataFact]
    public void MonstersSetOffPlates()
    {
        var (game, _) = Play("Map.160 15 12");
        var plates = new List<(int, int, int)>();
        game.Exchange.Attach(new AdHocComponent("plates", x => x.On<NpcEnteredTileEvent>(e => plates.Add((e.NpcNum, e.X, e.Y)))));
        Go(game, 0.5f);
        Assert.Empty(plates);
        Assert.Equal(NpcType.Monster, game.State.Npcs[0].Type);
        game.Do("npc_on 0");
        for (int i = 0; i < 100 && game.Scene == SceneId.World3D; i++)
            Go(game, 0.1f);

        output.WriteLine(string.Join(" ", plates));
        Assert.Equal((0, 15, 4), plates[0]); // The square where he appears counts as well
        Assert.Equal([5, 7, 9], plates.Select(x => x.Item3).Where(y => y is 5 or 7 or 9).Distinct());
        Assert.Equal(SceneId.Combat, game.Scene);
    }

    /// <summary>The same question on 2D maps, on nearly all squares of the plants of Umajo that eat insects: the swarm that comes there disappears, and no other one</summary>
    [GameDataTheory]
    [InlineData(216)]
    [InlineData(217)]
    [InlineData(218)]
    [InlineData(219)]
    public void WhoeverSetsOffTheChainDisappears(int map)
    {
        var (game, _) = Play($"Map.{map} 5 5");
        var data = Data(game);
        var question = data.Events.Select(x => x.Event).OfType<QueryNpcActiveEvent>().Select(x => (byte)x.NpcNum).Distinct().ToList();
        var zone = Enumerable.Range(0, data.Width * data.Height).Select(i => data.GetZone(i))
            .First(z => z?.Node != null && (z.Trigger & TriggerTypes.Npc) != 0 && z.Node.Event is QueryVerbEvent);
        Assert.True(question.Count > 20);
        foreach (var i in question)
            game.Do($"npc_on {i}");

        foreach (var number in new[] { question[^1], question[3], question[0] })
        {
            game.Exchange.Raise(new NpcEnteredTileEvent(number, zone.X, zone.Y), null);
            Assert.Equal([number], question.Where(i => game.State.IsNpcDisabled(MapId.None, i)));
            game.Do($"npc_on {number}");
        }

        Assert.Empty(game.Observer.Errors);
    }

    static bool IsOff(HeadlessGame game, int number) => game.State.IsNpcDisabled(MapId.None, (byte)number);
    static readonly int[] CrossingBalls = [17, 18, 19, 20];

    /// <summary>
    /// The hall of map 159: a plate sends a tame ball across the ways of four others. Each one that comes to its field goes out, and no other one.
    /// Before, balls didn't notice each other, so the plates behind them couldn't be reached without being burnt
    /// </summary>
    [GameDataFact]
    public void BallsPutEachOtherOut()
    {
        const int tame = 21;
        var (game, _) = Play("Map.159 5 8");
        Assert.All(CrossingBalls, i => Assert.False(IsOff(game, i)));
        Assert.True(IsOff(game, tame));
        var met = new List<int>();
        game.Exchange.Attach(new AdHocComponent("meetings", x => x.On<NpcEnteredTileEvent>(e =>
        {
            if (CrossingBalls.Contains(e.NpcNum) && !IsOff(game, tame) && Person(game, tame).Tile == (e.X, e.Y))
                met.Add(e.NpcNum);
        })));

        for (int turn = 0; turn < 12 && !CrossingBalls.All(i => IsOff(game, i)); turn++)
        {
            game.Do($"npc_on {tame}");
            Go(game, (6 + turn % 5) * SecondsPerStep, () => Assert.Equal(met.Distinct().Order(), CrossingBalls.Where(i => IsOff(game, i))));
            game.Do($"npc_off {tame}");
        }

        output.WriteLine(string.Join(" ", met));
        Assert.NotEmpty(met);
        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>Whoever comes to a field isn't somebody who stands there: the tame ball still sets off the end of its own way, where it goes out</summary>
    [GameDataFact]
    public void TheTameBallEndsItsWay()
    {
        var (game, _) = Play("Map.159 5 8");
        foreach (int i in CrossingBalls)
            game.Do($"npc_off {i}");

        game.Do("npc_on 21");
        Go(game, 8 * SecondsPerStep);
        Assert.False(IsOff(game, 21));
        Go(game, 6 * SecondsPerStep);
        Assert.True(IsOff(game, 21));
    }

    static void Put(Npc3D somebody, float x, float y)
    {
        somebody.State.MovementType = NpcMovement.Stationary;
        typeof(Npc3D).GetField("_position", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(somebody, new Vector2(x + 0.5f, y + 0.5f));
    }

    static void Put(NpcState somebody, int x, int y)
    {
        somebody.MovementType = NpcMovement.Stationary;
        (somebody.OldX, somebody.OldY) = (somebody.MoveToX, somebody.MoveToY) = ((ushort)x, (ushort)y);
    }

    static List<TriggerChainEvent> Listen(HeadlessGame game)
    {
        var seen = new List<TriggerChainEvent>();
        game.Exchange.Attach(new AdHocComponent("chains", x => x.On<TriggerChainEvent>(seen.Add)));
        return seen;
    }

    static void Tick(HeadlessGame game) => game.Exchange.Raise(new FastClockEvent(1), null);

    /// <summary>
    /// Somebody who has come one tick before stands there now, whatever his number. Before, a lower number was asked while the mark of the other one
    /// was still there. If both come at the same time, only the first one finds somebody whose mark isn't there yet
    /// </summary>
    [GameDataTheory]
    [InlineData(18, 0, true)]
    [InlineData(18, 1, true)]
    [InlineData(18, 2, true)]
    [InlineData(24, 0, false)]
    [InlineData(24, 1, true)]
    public void WhoeverCameOneTickBeforeStandsThere(int number, int ticks, bool isNoticed)
    {
        const int tame = 21;
        var (game, _) = Play("Map.159 5 8");
        for (int i = 0; i < 96; i++)
            game.Do($"npc_{(i == number || i == tame ? "on" : "off")} {i}");

        Put(Person(game, number), 6, 40);
        Put(Person(game, tame), 8, 40);
        Go(game, 0.1f);
        var seen = Listen(game);
        game.Exchange.Raise(new StartClockEvent(), null);
        Put(Person(game, tame), 10, 40);
        for (int i = 0; i <= ticks; i++)
        {
            if (i == ticks)
                Put(Person(game, number), 10, 40);
            Tick(game);
        }

        Assert.Equal(isNoticed ? 1 : 0, seen.Count(x => x.Source is { Trigger: TriggerType.Npc, X: 10, Y: 40 } && x.Source.NpcNumber == number));
    }

    [GameDataTheory]
    [InlineData(3, 7, 0, true)]
    [InlineData(3, 7, 1, true)]
    [InlineData(3, 7, 2, true)]
    [InlineData(7, 3, 0, false)]
    [InlineData(7, 3, 1, true)]
    public void WhoeverCameOneTickBeforeStandsThereIn2D(int number, int standing, int ticks, bool isNoticed)
    {
        var (game, _) = Play("Map.216 60 60");
        for (int i = 0; i < 96; i++)
            game.Do($"npc_{(i == number || i == standing ? "on" : "off")} {i}");

        var (he, other) = (game.State.Npcs[number], game.State.Npcs[standing]);
        var data = Data(game);
        (other.EventSet, other.EventIndex) = (data, FirstChain(data));
        other.Triggers = TriggerTypes.Npc;
        Put(he, 20, 20);
        Put(other, 24, 20);
        Go(game, 0.1f);
        var seen = Listen(game);
        game.Exchange.Raise(new StartClockEvent(), null);
        Put(other, 28, 20);
        for (int i = 0; i <= ticks; i++)
        {
            if (i == ticks)
                Put(he, 28, 20);
            Tick(game);
        }

        Assert.Equal((28, 20, 28, 20), (he.X, he.Y, other.X, other.Y));
        Assert.Equal(isNoticed ? 1 : 0, seen.Count(x => x.Source is { Trigger: TriggerType.Npc, X: 28, Y: 20 } && x.Source.NpcNumber == number));
    }

    // Something harmless that is there
    static ushort FirstChain(BaseMapData map) => map.Chains.First(x => x != EventNode.UnusedEventId && map.Events[x].Event is TextEvent or QueryEvent);

    /// <summary>Two on one field: the lower number is asked, and only that one</summary>
    [GameDataTheory]
    [InlineData(21, 23)]
    [InlineData(23, 21)]
    public void TheLowestNumberComesFirst(int first, int second)
    {
        var (game, _) = Play("Map.159 5 8");
        foreach (int i in new[] { first, second }) // In both orders, it doesn't matter who came first
        {
            game.Do($"npc_on {i}");
            Put(Person(game, i), 10, 40);
            Go(game, 0.1f);
        }

        ushort others = FirstChain(Data(game));
        Assert.NotEqual(others, game.State.Npcs[21].EventIndex);
        game.State.Npcs[23].EventIndex = others;
        var seen = Listen(game);
        game.Exchange.Raise(new NpcEnteredTileEvent(18, 10, 40), null);
        Assert.Equal([game.State.Npcs[21].EventIndex], seen.Select(x => x.EntryPoint));
    }

    /// <summary>The party comes to a field where somebody is: his event, or that of the field if his has been switched off, never both</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASwitchedOffEventDoesNotHideTheField(bool isSwitchedOff)
    {
        const int ball = 17;
        var (game, _) = Play("Map.159 5 8");
        var data = Data(game);
        var field = data.GetZone(3, 19); // The floor before the hole
        Assert.True((field.Trigger & TriggerTypes.Normal) != 0);
        Put(Person(game, ball), 3, 19);
        Go(game, 0.1f);
        ushort his = game.State.Npcs[ball].EventIndex;
        if (isSwitchedOff)
            game.Do($"chain_off Set {data.GetChainForEvent(his)}");

        var seen = Listen(game);
        game.Exchange.Raise(new PlayerEnteredTileEvent(3, 19), null);
        Assert.Equal([isSwitchedOff ? field.EventIndex : his], seen.Select(x => x.EntryPoint));
    }

    /// <summary>Figure and field never both, in 2D</summary>
    [GameDataTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void FigureAndSquareAreNeverBothIn2D(bool hasMark)
    {
        var (game, _) = Play("Map.216 60 60");
        var data = Data(game);
        var square = Enumerable.Range(0, data.Width * data.Height).Select(i => data.GetZone(i)).First(z => z?.Node != null && (z.Trigger & TriggerTypes.Npc) != 0 && z.X > 1);
        const int standing = 5;
        var somebody = game.State.Npcs[standing];
        Put(somebody, square.X, square.Y);
        Go(game, 0.1f);
        game.Do($"npc_on {standing}"); // His arrival has set off the square, which makes swarms disappear
        Go(game, 0.1f);
        Assert.Equal((square.X, square.Y), (somebody.X, somebody.Y));
        ushort his = data.Chains.First(x => x != EventNode.UnusedEventId && x != square.EventIndex && data.Events[x].Event is TextEvent or QueryEvent);
        (somebody.EventSet, somebody.EventIndex, somebody.Triggers) = (data, his, hasMark ? TriggerTypes.Npc : TriggerTypes.Normal);
        var seen = Listen(game);
        game.Exchange.Raise(new NpcEnteredTileEvent(9, square.X, square.Y), null);
        Assert.Equal([hasMark ? his : square.EventIndex], seen.Select(x => x.EntryPoint));
    }

    /// <summary>The same rule on 2D maps. Nobody in the data needs it there, so somebody gets the mark for this test</summary>
    [GameDataTheory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void SomebodyComesBeforeTheSquareIn2D(bool hasMark, bool isSwitchedOff, bool isSetOff)
    {
        var (game, _) = Play("Map.233 5 5");
        var data = Data(game);
        int number = Enumerable.Range(0, 96).First(i => game.State.Npcs[i] is { EventIndex: not EventNode.UnusedEventId } x && !x.Id.IsNone && x.Type != NpcType.Monster && x.X > 0 && !IsOff(game, i));
        var somebody = game.State.Npcs[number];
        if (hasMark)
            somebody.Triggers |= TriggerTypes.Npc;
        if (isSwitchedOff)
            game.Do($"chain_off Set {data.GetChainForEvent(somebody.EventIndex)}");

        Go(game, 0.1f);
        var seen = new List<TriggerChainEvent>();
        game.Exchange.Attach(new AdHocComponent("chains", x => x.On<TriggerChainEvent>(seen.Add)));
        game.Exchange.Raise(new NpcEnteredTileEvent(77, somebody.X, somebody.Y), null);
        var his = seen.Where(x => x.EntryPoint == somebody.EventIndex && x.Source is { Trigger: TriggerType.Npc, NpcNumber: 77 });
        Assert.Equal(isSetOff ? 1 : 0, his.Count());
    }

    /// <summary>All maps: who has an event for those who come to him? Everywhere else only the field counts, as before</summary>
    [GameDataFact]
    public void OnlyTheBallsOfKhamulonNoticeEachOther()
    {
        var (game, _) = Play("Map.110 45 40");
        var maps = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => game.Assets.LoadMap(x)).Where(x => x != null).ToList();
        var found = maps
            .SelectMany(map => map.Npcs.Select((npc, i) => (Map: map.Id.Id, Number: i, Npc: npc)))
            .Where(x => !x.Npc.Id.IsNone && x.Npc.Type != NpcType.Monster && (x.Npc.Triggers & TriggerTypes.Npc) != 0 && x.Npc.Node != null)
            .Select(x => (x.Map, x.Number));

        Assert.True(maps.Count > 100);
        Assert.Equal([(159, 21), (159, 23), (163, 7)], found); // 163 is a map for tests
    }

    /// <summary>Somebody who stands on a field comes before the field itself, unless he is a monster, has no event for it or it has been switched off</summary>
    [GameDataTheory]
    [InlineData("", 18, true, false)]
    [InlineData("chain_off Set 43", 18, false, true)]
    [InlineData("npc_off 23", 18, false, true)]
    public void SomebodyComesBeforeTheField(string before, int number, bool isOut, bool isFieldUsed)
    {
        var (game, _) = Play("Map.159 5 8");
        game.Do("npc_on 23");
        Go(game, 0.2f);
        Assert.Equal((16, 32), Person(game, 23).Tile);
        game.Do($"change_icon 16 32 AbsTemp Trigger {(int)TriggerTypes.Npc}"); // Its arrival has set off the field, which works only once
        game.Do("npc_on 21"); // The field switches it off
        if (before.Length > 0)
            game.Do(before);

        game.Exchange.Raise(new NpcEnteredTileEvent((byte)number, 16, 32), null);
        Assert.Equal(isOut, IsOff(game, number));
        Assert.Equal(isFieldUsed, IsOff(game, 21));
        Assert.All(CrossingBalls.Where(i => i != number), i => Assert.False(IsOff(game, i)));
    }

    static bool IsBetween(NpcWaypoint a, NpcWaypoint b, Vector2 at)
    {
        var (from, to) = (new Vector2(a.X + 0.5f, a.Y + 0.5f), new Vector2(b.X + 0.5f, b.Y + 0.5f));
        return Vector2.Distance(from, at) + Vector2.Distance(at, to) - Vector2.Distance(from, to) < 0.001f;
    }

    /// <summary>Whoever is switched on stands at the beginning of his way until the next 75 seconds begin, wherever he was before</summary>
    [GameDataFact]
    public void WhoeverIsSwitchedOnBeginsAgain()
    {
        const int ball = 4; // Five squares with two fields between them, and nobody else
        var (game, watcher) = Play("Map.147 5 5");
        for (int i = 0; i < 96; i++)
            game.Do($"npc_{(i == ball ? "on" : "off")} {i}");

        var start = Trip(Data(game), Data(game).Npcs[ball])[0];
        var middle = new Vector2(start.X + 0.5f, start.Y + 0.5f);
        var person = Person(game, ball);
        foreach (bool sameTime in new[] { true, false })
        {
            GoSteps(game, watcher, 2); // Not at the end yet, there he is sent back
            Go(game, 0.5f);
            Assert.True(Vector2.Distance(middle, person.Position) > 1);

            game.Do($"npc_off {ball}");
            if (!sameTime)
            {
                Go(game, 7); // Meanwhile he doesn't go on
                Assert.False(person.IsPresent);
            }
            game.Do($"npc_on {ball}");
            int now = watcher.Steps;
            GoSteps(game, watcher, 1, () =>
            {
                if (watcher.Steps == now)
                    Assert.Equal(middle, person.Position);
            });

            Go(game, 1);
            Assert.InRange(Vector2.Distance(middle, person.Position), 0.8f, 1.3f); // Half of the way to the second entry
        }

        Go(game, 2);
        var before = person.Position;
        game.Do($"npc_on {ball}"); // Is there already
        Go(game, 0.03f);
        Assert.InRange(Vector2.Distance(before, person.Position), 0, 0.2f);
    }

    /// <summary>The same for somebody on a 2D map, and for everybody when the party arrives</summary>
    [GameDataFact]
    public void OnArrivalEverybodyStandsAtTheBeginning()
    {
        foreach (var (map, number) in new[] { (157, 19), (147, 4), (219, 30) })
        {
            var (game, watcher) = Play($"Map.{map} 5 5");
            var start = Data(game).Npcs[number].Waypoints[0];
            var state = game.State.Npcs[number];
            game.Do($"npc_on {number}");
            Assert.Equal(1, state.WasActive);
            foreach (bool again in new[] { false, true })
            {
                if (again)
                {
                    GoSteps(game, watcher, 2);
                    Go(game, 0.1f);
                    Assert.True(state.WaypointIndex > 1);
                    game.Do($"npc_off {number}");
                    game.Do($"npc_on {number}");
                }

                Assert.Equal((start.X, start.Y, start.X, start.Y, 0), Way(state));
                GoSteps(game, watcher, 1);
                var next = Data(game).Npcs[number].Waypoints[1];
                Assert.Equal((start.X, start.Y, next.X, next.Y, 1), Way(state));
            }
        }
    }

    /// <summary>A saved game knows where everybody was on his trip</summary>
    [GameDataTheory]
    [InlineData(147, 4)]
    [InlineData(219, 30)]
    public void ASavedGameGoesOnWithTheTrip(int map, int number)
    {
        var (game, watcher) = Play($"Map.{map} 5 5");
        game.Do($"npc_on {number}");
        GoSteps(game, watcher, 3);
        Go(game, 0.2f);

        var before = Way(game.State.Npcs[number]);
        Assert.Equal(3, before.Item5);
        PartyRulesTests.WithSavedGame(game, () =>
        {
            Go(game, 5);
            Assert.NotEqual(before, Way(game.State.Npcs[number]));
            game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
            game.Exchange.FlushQueuedEvents();
            game.Run(1 / 60.0f);
            Assert.Equal(before, Way(game.State.Npcs[number]));
            game.Do($"npc_off {number}");
        });

        // Whoever is absent in it begins again when he is called, as always
        PartyRulesTests.WithSavedGame(game, () =>
        {
            game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
            game.Exchange.FlushQueuedEvents();
            game.Run(1 / 60.0f);
            Assert.Equal((before.Entry, 0), ((int)game.State.Npcs[number].WaypointIndex, (int)game.State.Npcs[number].WasActive));
            game.Do($"npc_on {number}");
            Assert.Equal((0, 1), ((int)game.State.Npcs[number].WaypointIndex, (int)game.State.Npcs[number].WasActive));
        });
    }

    /// <summary>
    /// The original only cleans the plans of those who arrive. After loading a game a ball without an event at the end of its way flies on to 255, 255,
    /// and a game saved there has it on its way. Here it begins again
    /// </summary>
    [GameDataFact]
    public void ABallThatIsFlyingAwayBeginsAgain()
    {
        const int ball = 9;
        var (game, _) = Play("Map.155 5 5");
        game.Do($"npc_on {ball}");
        var state = game.State.Npcs[ball];
        (state.OldX, state.OldY, state.MoveToX, state.MoveToY, state.WaypointIndex) = (72, 11, 255, 255, 7);
        PartyRulesTests.WithSavedGame(game, () =>
        {
            game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
            game.Exchange.FlushQueuedEvents();
            game.Run(1 / 60.0f);
            Assert.Equal((72, 28, 72, 28, 0), Way(game.State.Npcs[ball]));
        });
    }

    /// <summary>Nobody goes on with his trip while the party sleeps</summary>
    [GameDataTheory]
    [InlineData(147, 4)]
    [InlineData(219, 30)]
    public void ANightIsOneStepAtMost(int map, int number)
    {
        var (game, _) = Play($"Map.{map} 5 5");
        game.Do($"npc_on {number}");
        Go(game, 0.2f);
        int before = game.State.Npcs[number].WaypointIndex;
        game.Do(new SetTimeEvent { Time = game.State.Time.AddHours(8).AddMinutes(1) });
        Go(game, 0.04f);
        Assert.InRange(game.State.Npcs[number].WaypointIndex - before, 0, 2);
    }

    /// <summary>When several of them act in the same picture, the one with the lowest number begins. Each sets off the square first and then does his own deed</summary>
    [GameDataFact]
    public void TheOrderOfTheirDeeds()
    {
        var (game, _) = Play("Map.157 3 15"); // On the way of the first of three balls that fly side by side
        var deeds = new List<string>();
        game.Exchange.Attach(new AdHocComponent("deeds", x =>
        {
            x.On<NpcEnteredTileEvent>(e => deeds.Add($"{e.NpcNum}"));
            x.On<TriggerChainEvent>(e => { if (e.Source.AssetId.Type != AssetType.Map) deeds.Add("fire"); });
        }));

        var pictures = new List<string>();
        Go(game, 12 * SecondsPerStep, () =>
        {
            if (deeds.Contains("17"))
                pictures.Add(string.Join(" ", deeds));
            deeds.Clear();
        });

        output.WriteLine(string.Join(" | ", pictures.Distinct()));
        Assert.Contains("17 18 19", pictures);
        Assert.All(pictures, x => Assert.Matches("^(17( fire)?( 18 19)?( 24)?( |$))+$", x)); // After a fire the others wait for the text
        Assert.Contains(pictures, x => x.Contains("fire", StringComparison.Ordinal));
    }

    /// <summary>In a conversation nobody has come to a square, not even person 0</summary>
    [GameDataTheory]
    [InlineData(true, 0, true)] // The party counts as person 0, the original only compares numbers
    [InlineData(true, 4, false)]
    [InlineData(false, 0, false)]
    public void OnlyChainsOfTheMapKnowWhoHasSetThemOff(bool isOnMap, int number, bool isExpected)
    {
        var (game, _) = Play("Map.147 5 5");
        var yes = new EventNode(1, new NpcOffEvent(5));
        var question = new BranchNode(0, new QueryNpcActiveEvent((ushort)number, QueryOperation.NonZero, 0)) { Next = yes };
        game.Do("npc_on 5");
        var set = new TestEventSet(default, question, yes) { Id = isOnMap ? (AssetId)new MapId(147) : new EventSetId(AssetType.EventSet, 999) };
        game.Do(new TriggerChainEvent(set, 0, new EventSource(new MapId(147), TriggerType.Normal, 5, 5)));
        Assert.Equal(isExpected, game.State.IsNpcDisabled(MapId.None, 5));
    }

    /// <summary>Everybody moves before anybody does something. In the shaft of map 147 two balls never burn in the same picture</summary>
    [GameDataFact]
    public void TheBallsOfTheShaftComeOneAfterTheOther()
    {
        var (game, watcher) = Play("Map.147 15 16");
        int most = 0, last = 0;
        Go(game, 60 * SecondsPerStep, () =>
        {
            most = Math.Max(most, watcher.Hits.Count - last);
            last = watcher.Hits.Count;
        });

        output.WriteLine($"{watcher.Hits.Count} times in {watcher.Steps} steps, {most} in one picture");
        Assert.InRange(watcher.Hits.Count, 20, 30);
        Assert.Equal(1, most);
        Assert.Equal(SceneId.World3D, game.Scene);
    }
}
