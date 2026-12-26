using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Game;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>What time does on the maps of the game, and what other people do in the way of the party</summary>
[Collection(GameDataCollection.Name)]
public class MapTimeTests(ITestOutputHelper output)
{
    static HeadlessGame Play(string start)
    {
        var game = new HeadlessGame(true);
        game.Do($"new_game {start}");
        game.Run(0.5f);
        game.Observer.Errors.Clear();
        return game;
    }

    /// <summary>All of them measured in the original. It has a clock of its own for each kind of map (M2_MainLoop, M3_MainLoop).</summary>
    [GameDataTheory]
    [InlineData("Map.113 107 24", 187.5)] // Large figures
    [InlineData("Map.243 60 199", 187.5)]
    [InlineData("Map.201 125 104", 93.75)] // Small ones
    [InlineData("Map.218 92 92", 93.75)]
    [InlineData("Map.110 45 40", 37.5)] // 3D
    [InlineData("Map.122 37 6", 37.5)]
    public void EveryKindOfMapHasItsClock(string place, double speed)
    {
        var game = Play(place);
        int steps = 0;
        game.Exchange.Attach(new AdHocComponent("steps", x => x.On<StepElapsedEvent>(_ => steps++)));
        for (int i = 0; i < 96; i++) // Somebody could attack
            game.Exchange.Raise(new Formats.ScriptEvents.NpcOffEvent((byte)i), null);
        var start = game.State.Time;
        game.Run(8);
        double seconds = (game.State.Time - start).TotalSeconds;
        Assert.Equal(speed, seconds / 8, speed / 50);
        Assert.InRange(steps - seconds / 75, -1, 1);
    }

    /// <summary>In a fight and while the party looks at the map time stands still</summary>
    [GameDataFact]
    public void TimeStandsStillInFights()
    {
        var game = Play("Map.113 107 24");
        game.Exchange.Raise(new Formats.MapEvents.EncounterEvent((MonsterGroupId)Base.MonsterGroup.TwoSkrinn1, CombatBackgroundId.None), null);
        game.Run(0.2f);
        Assert.Equal(SceneId.Combat, game.Scene);
        var start = game.State.Time;
        game.Run(5);
        Assert.Equal(start, game.State.Time);
        game.Do("end_combat Victory");
        game.Run(1);
        Assert.Equal(SceneId.World2D, game.Scene);
        Assert.True(game.State.Time > start);
    }

    /// <summary>
    /// The plan has a square for every 75 seconds. Whoever has the wrong speed stops at every square, or falls behind and jumps.
    /// </summary>
    [GameDataTheory]
    [InlineData("Map.114 41 22")]
    [InlineData("Map.111 40 40")]
    [InlineData("Map.201 125 104")]
    public void PeopleWalkWithoutPause(string place)
    {
        var game = Play(place);
        var data = (MapData2D)game.Exchange.Resolve<IMapManager>().Current.MapData;
        int walking = 0, moving = 0, jumps = 0;
        var stopped = new HashSet<int>();
        for (int part = 1; part < 40; part++)
        {
            game.Do(new SetTimeEvent { Time = game.State.Time.Date.AddDays(1).AddMinutes(part * 35) });
            game.Run(3);
            var old = game.State.Npcs.Select(x => new Vector2(x.PixelX, x.PixelY)).ToArray();
            for (int picture = 0; picture < 40; picture++)
            {
                game.Run(1 / 30.0f);
                int step = ((IGameState)game.State).MTicksToday;
                for (int i = 0; i < data.Npcs.Count; i++)
                {
                    var (npc, state) = (data.Npcs[i], game.State.Npcs[i]);
                    var position = new Vector2(state.PixelX, state.PixelY);
                    float way = Vector2.Distance(position, old[i]);
                    old[i] = position;
                    if (npc.Waypoints is not { Length: 1152 } plan || state.MovementType is not (NpcMovement.Waypoints or NpcMovement.Waypoints2) || game.State.IsNpcDisabled(MapId.None, (byte)i))
                        continue;

                    // One before and one after, because our steps begin a little later
                    bool isOnTheWay = Enumerable.Range(step - 2, 4).All(s => plan[s] is var p && plan[s + 1] is var q && p != q && Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) <= 2);
                    if (!isOnTheWay)
                        continue;

                    walking++;
                    if (way > 0) moving++;
                    else stopped.Add(i);
                    if (way > 12) jumps++;
                }
            }
        }

        output.WriteLine($"{place}: {moving} of {walking} pictures, {jumps} jumps, some stopped: {string.Join(", ", stopped)}");
        Assert.True(walking > 100);
        Assert.True(moving > walking * 0.97);
        Assert.Equal(0, jumps);
    }

    /// <summary>
    /// The party once arrived in the gate of Beloveno where a guard stands, and couldn't leave the field any more.
    /// All arrivals of the data (exits, the points on the automap) and all places of people, with everybody at home, at six hours of the day.
    /// </summary>
    /// <remarks>
    /// With the faults of the original a second body hangs on the border of the field. In narrow corridors nobody gets past wide people
    /// then, there as well, so only the arrivals count.
    /// </remarks>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void NobodyHoldsTheParty(bool originalFaults)
    {
        var game = Play("Map.110 45 40");
        game.Do($"set User.Debug.OriginalFaults {originalFaults}");
        var entrances = DungeonTests.FindEntrances(game.Assets);
        var problems = new List<string>();
        int places = 0, inBodies = 0;
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x))
        {
            if (game.Assets.LoadMap(id) is not MapData3D data)
                continue;

            var arrivals = entrances[id].Concat(data.Automap.Select(p => ((int)p.X, (int)p.Y))).Distinct().ToList();
            if (arrivals.Count == 0)
                continue;

            game.Do("load_map Map.TorontoBegin");
            game.Do($"load_map {id}");
            if (game.Exchange.Resolve<IMapManager>().Current is not DungeonMap map || map.MapId != id)
            {
                output.WriteLine($"{id} can't be entered like that");
                continue;
            }

            for (int i = 0; i < data.Npcs.Count; i++)
                game.Do($"npc_on {i}");

            float margin = Collision3DStep.MarginFor(map.TileSize.X);
            for (int hour = 2; hour < 24; hour += 4)
            {
                game.Do(new SetTimeEvent { Time = game.State.Time.Date.AddHours(hour) });
                game.Run(1);
                if (game.Exchange.Resolve<IMapManager>().Current != map) // Something has led the party away
                    break;

                var detector = game.Exchange.Resolve<ICollisionManager>();
                var people = game.Exchange.Resolve<INpcBodies>().All.Where(x => x.IsPresent).Select(x => x.Position).ToList();
                foreach (var start in arrivals.Select(p => new Vector2(p.Item1 + 0.5f, p.Item2 + 0.5f)).Concat(originalFaults ? [] : people).Distinct())
                {
                    // Nobody ever arrives in walls, or in the niches where some monsters are waiting. See ThePartyGoesWhereTheOriginalLetsItGo
                    var (x, y) = ((int)start.X, (int)start.Y);
                    if (detector.IsTileBlocked(x, y, 0)
                        || detector.IsTileBlocked(x - 1, y, 0) && detector.IsTileBlocked(x + 1, y, 0) && detector.IsTileBlocked(x, y - 1, 0) && detector.IsTileBlocked(x, y + 1, 0))
                        continue;

                    places++;
                    if (detector.HitsObjectAt(start.X, start.Y, 0))
                        inBodies++;
                    if (!CanLeave(detector, start, margin))
                        problems.Add(FormattableString.Invariant($"{id} at {hour}: {start.X}, {start.Y}"));
                }
            }
        }

        output.WriteLine($"{places} places, {inBodies} of them inside of somebody or something");
        Assert.True(inBodies > 0);
        Assert.Empty(problems);
    }

    // With the steps that the party really takes, as far as the next field
    static bool CanLeave(ICollisionManager detector, Vector2 start, float margin)
    {
        const float step = 0.02f;
        var seen = new HashSet<(int, int)> { (0, 0) };
        var todo = new Queue<(int X, int Y)>();
        todo.Enqueue((0, 0));
        while (todo.TryDequeue(out var p))
        {
            var position = start + new Vector2(p.X, p.Y) * step;
            if (MathF.Floor(position.X) != MathF.Floor(start.X) || MathF.Floor(position.Y) != MathF.Floor(start.Y))
                return true;

            foreach (var (dx, dy) in new[] { (0, 1), (1, 0), (0, -1), (-1, 0) })
                if (Collision3DStep.IsAllowed(detector, position.X, position.Y, dx * step, dy * step, margin, 0) && seen.Add((p.X + dx, p.Y + dy)))
                    todo.Enqueue((p.X + dx, p.Y + dy));
        }

        return false;
    }

    static Vector2 At(HeadlessGame game) => game.Party.Leader.GetPosition() is var p ? new Vector2(p.X, p.Z) : default;

    [GameDataFact]
    public void ThePartyLeavesTheGateOfBeloveno()
    {
        var game = Play("Map.283 30 20");
        game.Do("teleport Map.283 30 3 South");
        var guard = game.Exchange.Resolve<INpcBodies>().All.First(x => x.Number == 8);
        Assert.Equal(new Vector2(30.5f, 3.5f), guard.Position);
        Assert.Equal(new Vector2(30.5f, 3.5f), At(game));

        // The first time somebody reads something here, in a window
        game.Run(0.1f);
        var texts = game.Exchange.Resolve<UAlbion.Game.Gui.Text.IConversationManager>();
        Assert.True(texts.HasText);
        game.Do("dismiss_message");
        Assert.False(texts.HasText);

        // On the next field an event takes the party on to 31, 5. In the original as well
        DungeonTests.Hold(game, "party_move_3d 0 1", 0.3f);
        Assert.Equal((31, 5), ((int)At(game).X, (int)At(game).Y));
    }

    /// <summary>The place, the angle and the horizon, not only the field and one of four directions</summary>
    [GameDataFact]
    public void TheExactPlaceIsSaved()
    {
        var game = Play("Map.110 45 40");
        DungeonTests.Hold(game, "party_move_3d 0 0 1", 0.4f);
        DungeonTests.Hold(game, "party_move_3d 0.7 0.3", 0.4f);
        game.Do("party_look_3d 1");
        var camera = (DungeonCamera)game.Exchange.Resolve<Core.Visual.ICameraProvider>().Camera;
        var before = (At(game), Yaw: MathF.IEEERemainder(camera.Yaw, MathF.Tau), camera.Horizon);
        Assert.NotEqual(new Vector2(MathF.Floor(before.Item1.X) + 0.5f, MathF.Floor(before.Item1.Y) + 0.5f), before.Item1);
        Assert.True(Math.Abs(before.Horizon) > 10);
        PartyRulesTests.WithSavedGame(game, () =>
        {
            game.Do("teleport Map.122 37 6 East");
            game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
            var after = (At(game), Yaw: MathF.IEEERemainder(camera.Yaw, MathF.Tau), camera.Horizon);
            Assert.True(Vector2.Distance(before.Item1, after.Item1) < 0.001f, $"{before} {after}");
            Assert.Equal(before.Yaw, after.Yaw, 0.001f);
            Assert.Equal(before.Horizon, after.Horizon, 0.51f);
        });
    }

    [GameDataFact]
    public void PeopleAreInTheWay()
    {
        // A guard at the gate of Jirinaar. He is 55 to 60 cm wide to each side
        var game = Play("Map.110 45 56");
        game.Exchange.Raise(new UAlbion.Formats.MapEvents.EventChainOffEvent(UAlbion.Formats.MapEvents.SwitchOperation.Set, 18, Base.Map.Jirinaar), null); // Otherwise he speaks first and sends the party back
        var guard = game.Exchange.Resolve<INpcBodies>().All.First(x => x.IsPresent && x.Position == new Vector2(45.5f, 55.5f));
        game.Do("party_turn North");
        DungeonTests.Hold(game, "party_move_3d 0 1", 2);
        Assert.InRange(At(game).Y - guard.Position.Y, 0.08f, 0.16f);
        Assert.Equal(45.5f, At(game).X, 0.01f);
    }

    /// <summary>When the party arrives where a stroller is, both of them can go on</summary>
    [GameDataTheory]
    [InlineData("Map.110 45 40")]
    [InlineData("Map.283 30 20")]
    public void StrollersGoOn(string place)
    {
        var game = Play(place);
        var stroller = game.Exchange.Resolve<INpcBodies>().All.First(x => x.IsPresent && x.State.MovementType == NpcMovement.RandomWander);
        game.Do($"party_jump {(int)stroller.Position.X} {(int)stroller.Position.Y}");
        game.Do($"camera_jump {(int)stroller.Position.X} {(int)stroller.Position.Y}");
        var (him, us) = (stroller.Position, At(game));
        Assert.True(Vector2.Distance(him, us) < 0.8f);
        float way = 0;
        for (int i = 0; i < 60; i++)
        {
            game.Exchange.Raise(new DismissMessageEvent(), null); // He may have something to say
            game.Run(0.1f);
            way = Math.Max(way, Vector2.Distance(stroller.Position, him));
        }

        Assert.True(way > 0.3f, $"{way}");
        Assert.Equal(us, At(game));
    }

    [GameDataFact]
    public void AfterAFlightTheMonstersWait()
    {
        var game = Play("Map.Drinno3 20 16");
        var data = (MapData3D)game.Exchange.Resolve<IMapManager>().Current.MapData;
        var hunter = Enumerable.Range(0, data.Npcs.Count).First(i => data.Npcs[i] is { Type: NpcType.Monster, Movement: NpcMovement.ChaseParty } x && !x.Id.IsNone);
        var home = data.Npcs[hunter].Waypoints[0];
        game.Do($"teleport Map.Drinno3 {home.X} {home.Y}");
        game.Run(0.2f);
        Assert.Equal(SceneId.Combat, game.Scene);
        game.Do("end_combat Retreat");
        game.Run(0.2f);
        Assert.Equal(SceneId.World3D, game.Scene);
        Assert.False(game.State.IsNpcDisabled(MapId.None, (byte)hunter));

        game.Run(7); // 300 seconds of the game, 8 of ours
        Assert.Equal(SceneId.World3D, game.Scene);
        game.Run(2);
        Assert.Equal(SceneId.Combat, game.Scene);
    }

    /// <summary>On 2D maps as well: whoever the party has fled from comes back, whoever is beaten never does</summary>
    [GameDataFact]
    public void MonstersOn2DMaps()
    {
        int fights = 0;
        foreach (var name in new[] { "Map.Maini", "Map.Maini3", "Map.Maini4", "Map.GratogelSouth" })
        {
            var game = Play($"{name} 20 20");
            var data = (MapData2D)game.Exchange.Resolve<IMapManager>().Current.MapData;
            byte i = (byte)Enumerable.Range(0, data.Npcs.Count).First(i => data.Npcs[i] is { Type: NpcType.Monster, Movement: NpcMovement.ChaseParty } x
                && x.Id.Type == AssetType.MonsterGroup && x.Id != (AssetId)(MonsterGroupId)Base.MonsterGroup.Empty);
            for (int other = 0; other < data.Npcs.Count; other++)
                if (other != i)
                    game.Exchange.Raise(new Formats.ScriptEvents.NpcOffEvent((byte)other), null);

            bool meet()
            {
                var npc = game.State.Npcs[i];
                game.Do($"party_jump {npc.X} {npc.Y}");
                game.Run(0.3f);
                game.Exchange.Raise(new DismissMessageEvent(), null); // "Attack!"
                game.Run(0.1f);
                return game.Scene == SceneId.Combat;
            }

            Assert.True(meet(), name);
            game.Do("end_combat Retreat");
            game.Run(0.3f);
            Assert.Equal(SceneId.World2D, game.Scene);
            Assert.False(game.State.IsNpcDisabled(MapId.None, i));

            game.Do("party_jump 20 20");
            game.Run(4); // So long they leave the party alone
            Assert.True(meet(), name);
            fights++;
            game.Do("end_combat Victory");
            game.Run(0.3f);
            Assert.True(game.State.IsNpcDisabled(MapId.None, i));
            Assert.False(meet(), name);
        }

        Assert.True(fights > 0);
    }

    /// <summary>With small figures everything goes half as fast. Measured in the original: 2.6 squares per second, with large ones about 5</summary>
    [GameDataTheory]
    [InlineData("Map.111 40 40", 5.0)]
    [InlineData("Map.201 125 104", 2.5)]
    public void ThePartyWalksWithTheSpeedOfTheFigures(string place, double expected)
    {
        var game = Play(place);
        var map = game.Exchange.Resolve<IMapManager>().Current;
        var directions = new[] { (0, 1), (1, 0), (0, -1), (-1, 0) };
        double best = 0;
        foreach (var (x, y) in directions) // Where there is room
        {
            var start = map.PartyPosition;
            for (int i = 0; i < 60; i++)
            {
                game.Do($"party_move {x} {y}");
                game.Run(1 / 30.0f);
            }

            best = Math.Max(best, (Math.Abs(map.PartyPosition.X - start.X) + Math.Abs(map.PartyPosition.Y - start.Y)) / 2.0);
        }

        Assert.Equal(expected, best, 0.51);
    }

    /// <summary>What an event chain of a square does, it does again with every step as long as the party stays (Next_step)</summary>
    [GameDataTheory]
    [InlineData("Map.111 29 16", 0.4f)]
    [InlineData("Map.201 124 148", 0.8f)]
    [InlineData("Map.110 45 49", 2.0f)]
    public void TheSquareOfThePartyActsAgain(string place, float seconds)
    {
        var game = Play(place);
        int count = 0;
        int x = game.Exchange.Resolve<IMapManager>().Current.PartyPosition.X; // Large figures stand on the next one as well
        game.Exchange.Attach(new AdHocComponent("chains", c => c.On<TriggerChainEvent>(e => { if (e.Source.Trigger == TriggerType.Normal && e.Source.X == x) count++; })));
        game.Run(seconds * 10);
        Assert.InRange(count, 9, 11);
    }
}
