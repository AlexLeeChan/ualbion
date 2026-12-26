using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Base;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// Whoever hunts the party on 2D maps, and what other people are for it there (NPCS.C). All of them once ran away to the
/// north-west corner of the map.
/// </summary>
[Collection(GameDataCollection.Name)]
public class Hunt2DTests(ITestOutputHelper output)
{
    /// <summary>The same numbers every time, so that a failure can be repeated</summary>
    sealed class SeededRandom(int seed) : ServiceComponent<IRandom>, IRandom
    {
        readonly Random _random = new(seed);
        public int Generate(int max) => _random.Next(max);
    }

    static HeadlessGame Play(string start, int seed = 1)
    {
        var game = new HeadlessGame(true, new SeededRandom(seed));
        game.Do($"new_game {start}");
        game.Run(0.5f);
        game.Observer.Errors.Clear();
        return game;
    }

    static MapData2D Data(HeadlessGame game) => (MapData2D)game.Exchange.Resolve<IMapManager>().Current.MapData;
    static IEnumerable<MapEventZone> AllZones(MapData2D map) => Enumerable.Range(0, map.Width * map.Height).Select(i => map.GetZone(i));
    static bool IsAttacked(HeadlessGame game) => game.Observer.Seen.OfType<ShowMessageEvent>().Any(x => x.TextId == SystemText.Misc_Attack);
    static (int X, int Y) At(NpcState npc) => (npc.X, npc.Y);
    static int Distance((int X, int Y) a, (int X, int Y) b) => (int)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>Goes on until something happens or the time is over</summary>
    static bool RunUntil(HeadlessGame game, float seconds, Func<bool> isOver)
    {
        for (float t = 0; t < seconds; t += 0.1f)
        {
            if (isOver())
                return true;
            game.Run(0.1f);
        }

        return isOver();
    }

    // A monster with the party some squares away, and nobody else
    static (HeadlessGame Game, int Number, NpcState Monster) Meet(string map, int distance, Func<HeadlessGame, int, bool> isWanted = null)
    {
        var game = Play($"{map} 20 20");
        var data = Data(game);
        var ground = game.Exchange.Resolve<IGround2D>();
        for (int i = 0; i < data.Npcs.Count; i++)
        {
            if (data.Npcs[i] is not { Type: NpcType.Monster, Movement: NpcMovement.ChaseParty } npc || npc.Id == (AssetId)(MonsterGroupId)MonsterGroup.Empty || isWanted?.Invoke(game, i) == false)
                continue;

            var (x, y) = ((int)npc.Waypoints[0].X, (int)npc.Waypoints[0].Y);
            foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) })
            {
                if (!Enumerable.Range(1, distance).All(k => game.Exchange.Resolve<ICollisionManager>().IsOccupied(x + dx * (k - 1), y + dy * (k - 1), x + dx * k, y + dy * k) == false))
                    continue;

                for (int other = 0; other < data.Npcs.Count; other++)
                    game.Exchange.Raise(other == i ? new NpcOnEvent((byte)other) : new NpcOffEvent((byte)other), null);
                game.Do($"party_jump {x + dx * distance} {y + dy * distance}");
                game.Observer.Seen.Clear();
                return (game, i, game.State.Npcs[i]);
            }
        }

        throw new InvalidOperationException($"No monster on {map} with a free way");
    }

    static void EndFight(HeadlessGame game, string result)
    {
        Assert.True(IsAttacked(game));
        game.Exchange.Raise(new DismissMessageEvent(), null); // "Attack!"
        game.Run(0.3f);
        Assert.Equal(SceneId.Combat, game.Scene);
        game.Do($"end_combat {result}");
        game.Run(0.2f);
        game.Observer.Seen.Clear();
    }

    /// <summary>
    /// A monster stops the time when it attacks. The party finished its step in the same moment all the same, so the scene at the
    /// shrine of Srimalinar began behind the window "Attack!"
    /// </summary>
    [GameDataTheory]
    [InlineData("Map.Nakiridaani")] // Small figures
    [InlineData("Map.TorontoBegin")] // Large ones
    public void AnAttackComesBeforeTheNextStep(string map)
    {
        var game = Play($"{map} 20 20");
        var ground = game.Exchange.Resolve<ICollisionManager>();
        var (x, y) = Enumerable.Range(0, 60 * 60).Select(i => (X: 10 + i % 60, Y: 10 + i / 60)) // Somewhere with a free way to the east
            .First(q => Enumerable.Range(0, 6).All(i => !ground.IsOccupied(q.X + i, q.Y, q.X + i + 1, q.Y)));
        for (int i = 0; i < Data(game).Npcs.Count; i++)
            game.Exchange.Raise(new NpcOffEvent((byte)i), null);
        game.Do($"party_jump {x} {y}");
        game.Exchange.Raise(new PartyTurnEvent(Formats.Direction.East), null);
        var squares = new List<PlayerEnteredTileEvent>();
        game.Exchange.Attach(new AdHocComponent("squares", x => x.On<PlayerEnteredTileEvent>(squares.Add)));
        void Tick() => game.Exchange.Raise(new FastClockEvent(1), null);
        void Walk() => game.Exchange.Raise(new PartyMoveEvent(1, 0), null);

        Walk();
        Tick();
        Assert.Single(squares);
        for (int i = 0; i < 60; i++) // Until it is there
            Tick();

        Walk();
        game.Exchange.Raise(new StopClockEvent(), null); // As a monster does that hears of the tick before the party
        Tick();
        Assert.Single(squares);

        game.Exchange.Raise(new StartClockEvent(), null);
        Walk();
        Tick();
        Assert.Equal(2, squares.Count); // Afterwards it goes on
    }

    /// <summary>
    /// Straight at the party, a square with every step, and then the right fight begins: after "Attack!" and not before the two are a
    /// square apart with small figures, or two with large ones
    /// </summary>
    [GameDataTheory]
    [InlineData("Map.Nakiridaani", 5)]
    [InlineData("Map.Nakiridaani", 9)]
    [InlineData("Map.GratogelNorth", 5)]
    [InlineData("Map.Drinno2D", 5)]
    public void AMonsterComesAndAttacks(string map, int distance)
    {
        var (game, _, monster) = Meet(map, distance);
        var party = game.Exchange.Resolve<IMapManager>().Current.PartyPosition;
        var fights = new List<EncounterEvent>();
        game.Exchange.Attach(new AdHocComponent("fights", x => x.On<EncounterEvent>(fights.Add)));
        bool isLarge = game.Exchange.Resolve<IGround2D>().HasLargeFigures;
        float secondsPerSquare = isLarge ? 0.4f : 0.8f;
        var way = new List<(int, int)> { At(monster) };
        Assert.True(RunUntil(game, secondsPerSquare * (distance + 3), () =>
        {
            if (way[^1] != At(monster))
                way.Add(At(monster));
            return IsAttacked(game);
        }), string.Join(" ", way));

        Assert.Equal(Distance(way[0], way[^1]) + 1, way.Count); // No way around
        float exact = MathF.Sqrt(MathF.Pow(monster.PixelX / 16 - party.X, 2) + MathF.Pow(monster.PixelY / 16 - party.Y, 2));
        Assert.InRange(exact, isLarge ? 1.7f : 0.7f, isLarge ? 2.07f : 1.07f);
        Assert.Empty(fights);
        game.Exchange.Raise(new DismissMessageEvent(), null);
        game.Run(0.2f);
        Assert.Equal((MonsterGroupId)monster.Id, Assert.Single(fights).GroupId);
        Assert.Equal(SceneId.Combat, game.Scene);
    }

    /// <summary>
    /// Compared with the original in DOSBox, from the same saved game: a group of monsters of map 200 goes around a plant. The squares were read
    /// from the memory of the original while the party stood still, and it attacked when it had come to the last one
    /// </summary>
    [GameDataFact]
    public void SameWayAsInTheOriginal()
    {
        var game = Play("Map.TorontoBegin 33 77");
        for (int i = 0; i < 96; i++)
            if (i != 22)
                game.Do($"modify_npc_off Set {i} Map.Nakiridaani");
        for (int i = 0; i < 250; i++) // Now and then others come in the original as well
            game.Do($"chain_off Set {i} Map.Nakiridaani");
        game.Do("teleport Map.Nakiridaani 113 217 South");
        game.Observer.Seen.Clear();

        var monster = game.State.Npcs[22];
        var way = new List<(int, int)>();
        Assert.True(RunUntil(game, 15, () =>
        {
            if (way.Count == 0 || way[^1] != (monster.MoveToX, monster.MoveToY))
                way.Add((monster.MoveToX, monster.MoveToY));
            return IsAttacked(game);
        }), string.Join(" ", way));

        output.WriteLine(string.Join(" ", way));
        Assert.Equal((105, 222), way[0]);
        Assert.Equal([(109, 220), (109, 219), (110, 218), (111, 217), (112, 217)], way[^5..]);
    }

    /// <summary>All monsters of all 2D maps who have a free way to the party: they come</summary>
    [GameDataFact]
    public void EverybodyWhoHuntsComes()
    {
        int all = 0;
        var problems = new List<string>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x).ToList())
        {
            if (HeadlessGame.LoadAssets().Resolve<Formats.IAssetManager>().LoadMap(id) is not MapData2D { Npcs: var people } || !people.Any(x => x is { Type: NpcType.Monster, Movement: NpcMovement.ChaseParty }))
                continue;

            for (int k = 0; k < 6; k++)
            {
                int skip = k * 5, seen = 0;
                (HeadlessGame Game, int Number, NpcState Monster) x;
                try { x = Meet(id.ToString(), 5, (_, _) => seen++ >= skip); }
                catch (InvalidOperationException) { break; }

                all++;
                if (!RunUntil(x.Game, 7, () => IsAttacked(x.Game)))
                    problems.Add($"{id} {x.Number} {x.Monster.Id} is at {At(x.Monster)}, the party at {x.Game.Exchange.Resolve<IMapManager>().Current.PartyPosition}");
            }
        }

        output.WriteLine($"{all} tried");
        Assert.True(all > 20);
        Assert.Empty(problems);
    }

    /// <summary>In the wilderness they see 10 squares far. Before that nothing happens at all, and later they stroll until they see the party again</summary>
    [GameDataFact]
    public void TheySeeTenSquaresFar()
    {
        var (game, _, monster) = Meet("Map.Nakiridaani", 3);
        var home = At(monster);
        var map = game.Exchange.Resolve<IMapManager>().Current;
        game.Do($"party_jump {home.X + 11} {home.Y}");
        game.Run(4);
        Assert.Equal(home, At(monster));
        Assert.False(IsWatched(game));

        game.Do($"party_jump {home.X + 10} {home.Y}");
        game.Run(2.5f);
        Assert.NotEqual(home, At(monster));
        Assert.True(IsWatched(game));

        game.Do($"party_jump {At(monster).Item1} {(home.Y > 60 ? home.Y - 40 : home.Y + 40)}");
        var places = new HashSet<(int, int)>();
        for (int i = 0; i < 30; i++)
        {
            game.Run(0.8f);
            places.Add(At(monster));
        }

        Assert.False(IsWatched(game));
        Assert.True(places.Count > 8, $"{places.Count}");
        Assert.True(Distance(At(monster), map.PartyPosition) > 10);
    }

    static bool IsWatched(HeadlessGame game) => game.Exchange.Resolve<IMapManager>().Current.IsPartyWatched;

    /// <summary>Whoever has fled has 4 steps of 75 seconds in advance. Whoever is beaten never comes back</summary>
    [GameDataFact]
    public void AfterAFlightTheyWait()
    {
        var (game, number, monster) = Meet("Map.Nakiridaani", 3);
        Assert.True(RunUntil(game, 6, () => IsAttacked(game)));
        EndFight(game, "Retreat");
        Assert.Equal(SceneId.World2D, game.Scene);
        var place = At(monster);
        Assert.False(RunUntil(game, 2.2f, () => IsAttacked(game)));
        Assert.InRange(Distance(place, At(monster)), 0, 1); // He may finish his last step
        Assert.True(RunUntil(game, 1.5f, () => IsAttacked(game)));

        EndFight(game, "Victory");
        Assert.True(game.State.IsNpcDisabled(MapId.None, (byte)number));
        Assert.False(RunUntil(game, 5, () => IsAttacked(game)));
    }

    /// <summary>
    /// The four steps are in the saved game, as in the original's: before, whoever loaded one that was saved right after a flight was attacked at once. On another
    /// map, or after a rest, they are over
    /// </summary>
    [GameDataFact]
    public void TheHeadStartIsSaved()
    {
        const ushort slot = 93;
        var (game, number, _) = Meet("Map.Nakiridaani", 3);
        Assert.True(RunUntil(game, 6, () => IsAttacked(game)));
        EndFight(game, "Retreat");
        Assert.InRange(game.State.MonsterPause, 3, 4);
        var path = game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{slot:D3}");
        try
        {
            game.Exchange.Raise(new SaveGameEvent(slot, "test"), null);
            int saved = game.State.MonsterPause;
            game.Run(4);
            Assert.Equal(0, game.State.MonsterPause);

            var other = new HeadlessGame(true);
            other.Exchange.Raise(new LoadGameEvent(slot), null);
            Assert.Equal(saved, other.State.MonsterPause);
            other.Observer.Seen.Clear();
            Assert.False(RunUntil(other, 1.4f, () => IsAttacked(other)));
            Assert.True(RunUntil(other, 3, () => IsAttacked(other)));

            other = new HeadlessGame(true);
            other.Exchange.Raise(new LoadGameEvent(slot), null);
            other.Do("teleport Map.TorontoBegin 31 76");
            Assert.Equal(0, other.State.MonsterPause);
        }
        finally { System.IO.File.Delete(path); }
    }

    /// <summary>A flight gives the party a chance: it is twice as fast</summary>
    [GameDataFact]
    public void ThePartyCanGetAway()
    {
        var (game, _, monster) = Meet("Map.Nakiridaani", 4);
        var map = game.Exchange.Resolve<IMapManager>().Current;
        var start = map.PartyPosition;
        var (dx, dy) = (Math.Sign(start.X - monster.X), Math.Sign(start.Y - monster.Y));
        for (int i = 0; i < 90 && !IsAttacked(game); i++)
        {
            game.Do($"party_move {dx} {dy}");
            game.Run(1 / 30.0f);
        }

        Assert.False(IsAttacked(game));
        Assert.True(Distance(map.PartyPosition, At(monster)) >= 5);
    }

    /// <summary>Around things in the way, and not through them</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheyGoAroundThings(bool originalFaults)
    {
        // Monsters with something between them and the party
        var game = Play("Map.Nakiridaani 20 20");
        game.Do($"set User.Debug.OriginalFaults {originalFaults}");
        var data = Data(game);
        var ground = game.Exchange.Resolve<IGround2D>();
        bool isSolid(int x, int y) => (ground.GetFlags(x, y) & TileFlags.Solid) != 0;
        int tried = 0, came = 0;
        for (int other = 0; other < data.Npcs.Count; other++)
            game.Exchange.Raise(new NpcOffEvent((byte)other), null);

        for (int i = 0; i < data.Npcs.Count && tried < 25; i++)
        {
            if (data.Npcs[i] is not { Type: NpcType.Monster, Movement: NpcMovement.ChaseParty } npc || npc.Id == (AssetId)(MonsterGroupId)MonsterGroup.Empty)
                continue;

            var (x, y) = ((int)npc.Waypoints[0].X, (int)npc.Waypoints[0].Y);
            var goal = new[] { (6, 0), (0, 6), (-6, 0), (0, -6), (5, 3), (-5, 3), (5, -3), (-5, -3) }
                .Select(d => (X: x + d.Item1, Y: y + d.Item2))
                .FirstOrDefault(p => !isSolid(p.X, p.Y) && p.X > 2 && p.Y > 2 && p.X < ground.Width - 2 && p.Y < ground.Height - 2
                    && Enumerable.Range(1, 5).Any(k => isSolid(x + (p.X - x) * k / 6, y + (p.Y - y) * k / 6)));
            if (goal == default)
                continue;

            tried++;
            game.Do($"party_jump {goal.X} {goal.Y}");
            game.Observer.Seen.Clear();
            game.Exchange.Raise(new NpcOnEvent((byte)i), null);
            var monster = game.State.Npcs[i];
            var old = At(monster);
            bool isHere = RunUntil(game, 30, () =>
            {
                Assert.False(At(monster) != old && isSolid(monster.X, monster.Y), $"{i} is inside of something at {At(monster)}");
                return IsAttacked(game);
            });

            if (isHere)
            {
                came++;
                EndFight(game, "Victory");
            }

            game.Exchange.Raise(new NpcOffEvent((byte)i), null);
        }

        output.WriteLine($"{came} of {tried} came");
        Assert.True(tried >= 10 && came >= tried / 2, $"{came} of {tried}");
    }

    /// <summary>In scenes led by a script nobody attacks, and nobody sees the party</summary>
    [GameDataFact]
    public void NobodyDisturbsAScene()
    {
        var (game, _, monster) = Meet("Map.Nakiridaani", 3);
        var place = At(monster);
        var nodes = new[] { new EventNode(0, new GameUpdateEvent(120)) };
        var scene = new Formats.Assets.ScriptEventSet(new ScriptId(AssetType.Script, 1), default, nodes);
        game.Exchange.Raise(new TriggerChainEvent(scene, 0, new EventSource(MapId.None, TriggerType.Default)), null);
        for (int i = 0; i < 100 && game.Exchange.Resolve<IEventManager>().Contexts.Count > 0; i++)
            game.Run(0.2f);

        Assert.False(IsAttacked(game));
        Assert.Equal(place, At(monster));
    }

    /// <summary>
    /// A script takes somebody over in the middle of a step: he still gets to the next square, without a jump of his picture, and all the steps of
    /// the script count from there (Lock_NPC, Move_locked_NPC)
    /// </summary>
    [GameDataTheory]
    [InlineData(0.1f)]
    [InlineData(0.4f)]
    [InlineData(0.7f)]
    public void ScriptsBeginOnTheNextSquare(float seconds)
    {
        var (game, number, monster) = Meet("Map.Nakiridaani", 5);
        Assert.True(RunUntil(game, 2, () => (monster.OldX, monster.OldY) != (monster.MoveToX, monster.MoveToY)));
        var start = (monster.MoveToX, monster.MoveToY);
        Assert.True(RunUntil(game, 2, () => (monster.MoveToX, monster.MoveToY) != start)); // The next step begins
        game.Run(seconds);
        var (from, goal, picture) = ((monster.OldX, monster.OldY), (X: monster.MoveToX, Y: monster.MoveToY), monster.PixelX);
        Assert.NotEqual(from, goal);

        game.Exchange.Raise(new NpcLockEvent((byte)number), null);
        game.Run(1 / 30f);
        Assert.InRange(Math.Abs(monster.PixelX - picture), 0, 5);
        game.Run(1);
        Assert.Equal((goal.X, goal.Y), At(monster));
        Assert.Equal((goal.X * 16f, goal.Y * 16f), (monster.PixelX, monster.PixelY));

        game.Exchange.Raise(new NpcMoveEvent((byte)number, 0, 1), null);
        game.Run(1);
        Assert.Equal((goal.X, goal.Y + 1), At(monster));
    }

    /// <summary>Somebody who is put somewhere else in the middle of a step doesn't slide back, and nothing holds him there afterwards</summary>
    [GameDataTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhoeverJumpsForgetsHisStep(bool isLocked)
    {
        var (game, number, monster) = Meet("Map.Nakiridaani", 5);
        var (x, y) = At(monster);
        if (isLocked)
            game.Exchange.Raise(new NpcLockEvent((byte)number), null);
        game.Exchange.Raise(new NpcMoveEvent((byte)number, 0, 1), null);
        game.Run(0.1f);
        game.Exchange.Raise(new NpcJumpEvent((byte)number, x, y), null);
        Assert.False(monster.HasTarget);
        Assert.Equal((x, y), At(monster));
        if (isLocked)
        {
            game.Run(1.5f);
            Assert.Equal((x, y), At(monster));
            Assert.Equal((x * 16f, y * 16f), (monster.PixelX, monster.PixelY));
            return;
        }

        game.Run(1.2f); // Hunts again with the next step
        Assert.NotEqual((x, y), At(monster));
    }

    /// <summary>The party is put somewhere else while it turns: there it walks at once, whatever it was doing before</summary>
    [GameDataFact]
    public void ThePartyJumpsWithoutItsPast()
    {
        float Walk(bool turnsFirst)
        {
            var game = Play("Map.TorontoBegin 33 77");
            game.Do("party_turn East");
            void Go(int x, int y)
            {
                game.Exchange.Raise(new PartyMoveEvent(x, y), null);
                game.Run(1 / 60f);
            }

            if (turnsFirst)
                Go(0, -1);
            game.Exchange.Raise(new PartyTurnEvent(UAlbion.Formats.Direction.East), null);
            game.Exchange.Raise(new PartyJumpEvent(33, 77), null);
            Go(1, 0);
            return game.Party.Leader.GetPosition().X;
        }

        Assert.True(Walk(false) > 33);
        Assert.Equal(Walk(false), Walk(true));
    }

    /// <summary>Nothing moves while the menu of the right button is open, as in the original. Afterwards the hunt goes on</summary>
    [GameDataFact]
    public void TheMenuStopsEverybody()
    {
        var (game, _, monster) = Meet("Map.Nakiridaani", 4);
        var menu = new UAlbion.Game.Gui.Controls.ContextMenu();
        game.Exchange.Attach(menu);
        var clock = game.Exchange.Resolve<IClock>();
        for (int i = 0; i < 2; i++)
        {
            game.Run(0.9f);
            var (place, time) = ((monster.PixelX, monster.PixelY), game.State.Time);
            game.Exchange.Raise(new ContextMenuEvent(default, new LiteralText("Menu"), [new ContextMenuOption(new LiteralText("Something"), null, ContextMenuGroup.Actions)]), null);
            game.Run(4);
            Assert.Equal((place, time), ((monster.PixelX, monster.PixelY), game.State.Time));
            game.Exchange.Raise(new CloseWindowEvent(), null);
            Assert.True(clock.IsRunning);
        }

        Assert.True(RunUntil(game, 6, () => IsAttacked(game)));

        // The menu of a clock that stands still doesn't start it
        Assert.False(clock.IsRunning);
        game.Exchange.Raise(new ContextMenuEvent(default, new LiteralText("Menu"), [new ContextMenuOption(new LiteralText("Something"), null, ContextMenuGroup.Actions)]), null);
        game.Exchange.Raise(new CloseWindowEvent(), null);
        Assert.False(clock.IsRunning);
    }

    /// <summary>In the moment in which the two turn to each other another game is loaded</summary>
    [GameDataFact]
    public void LoadingWhileTheyTurn()
    {
        var (game, _, monster) = Meet("Map.Nakiridaani", 3);
        Assert.True(monster.X > game.Exchange.Resolve<IMapManager>().Current.PartyPosition.X);
        game.Do("party_turn West"); // Looks away
        PartyRulesTests.WithSavedGame(game, () =>
        {
            var clock = game.Exchange.Resolve<IClock>();
            for (int i = 0; i < 600 && clock.IsRunning; i++)
                game.Run(1 / 30f);
            Assert.False(clock.IsRunning);
            Assert.False(IsAttacked(game)); // They still turn

            game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
            game.Exchange.FlushQueuedEvents();
            game.Run(0.5f);
            Assert.False(IsAttacked(game));
            Assert.True(clock.IsRunning);
            Assert.Empty(game.Observer.Errors);
            Assert.True(RunUntil(game, 8, () => IsAttacked(game))); // The hunt of the saved game
        });
    }

    /// <summary>A scene that leads the party right in front of a monster goes on to its end. The fight comes afterwards</summary>
    [GameDataFact]
    public void ScenesEndBeforeTheFight()
    {
        var (game, _, monster) = Meet("Map.Nakiridaani", 3);
        var nodes = new[] { new EventNode(0, new GameUpdateEvent(60)) };
        var scene = new Formats.Assets.ScriptEventSet(new ScriptId(AssetType.Script, 1), default, nodes);
        game.Exchange.Raise(new TriggerChainEvent(scene, 0, new EventSource(MapId.None, TriggerType.Default)), null);
        game.Exchange.Raise(new PartyJumpEvent(monster.X, monster.Y), null);
        while (game.Exchange.Resolve<IEventManager>().Contexts.Count > 0)
        {
            Assert.False(IsAttacked(game));
            game.Run(0.1f);
        }

        Assert.True(RunUntil(game, 5, () => IsAttacked(game)));
    }

    /// <summary>
    /// People who come to the party do something when they are on its square, not before. In the Hunter Clan the hunter comes and speaks
    /// (person 14 of map 111). In towns nobody has to see the party for that
    /// </summary>
    [GameDataFact]
    public void TheHunterOfTheClanComes()
    {
        const int hunter = 14;
        var game = Play("Map.HunterClan 24 64");
        var chains = new List<TriggerChainEvent>();
        game.Exchange.Attach(new AdHocComponent("chains", x => x.On<TriggerChainEvent>(chains.Add)));
        game.Do($"npc_on {hunter}");
        var npc = game.State.Npcs[hunter];
        Assert.False(chains.Any(x => x.EntryPoint == npc.EventIndex));
        Assert.True(RunUntil(game, 40, () => chains.Any(x => x.EntryPoint == npc.EventIndex)), $"{At(npc)}");
        Assert.Equal(game.Exchange.Resolve<IMapManager>().Current.PartyPosition, At(npc));
    }

    /// <summary>Nobody walks through others, but people don't mind the party: they come to its square (Check_2D_NPC_collision)</summary>
    /// <summary>
    /// Whoever comes to the square of the party does his deed at once. When the party turns at the same moment, everything on its square happens
    /// again, and he is on it by then, but once is enough. Afterwards he counts like everybody who stands there
    /// </summary>
    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, int.Parse(Environment.GetEnvironmentVariable("ALBION_SEEDS") ?? "3", System.Globalization.CultureInfo.InvariantCulture)).Select(x => new object[] { x });

    [GameDataTheory]
    [MemberData(nameof(Seeds))]
    public void WhoeverComesDoesHisDeedOnce(int seed)
    {
        var game = Play("Map.Nakiridaani 20 20", seed); // There are things that crawl after the party
        var ground = game.Exchange.Resolve<ICollisionManager>();
        var crawlers = Enumerable.Range(0, 96)
            .Where(i => game.State.Npcs[i] is { Type: not NpcType.Monster, MovementType: NpcMovement.ChaseParty, EventIndex: not EventNode.UnusedEventId } x && (x.Triggers & TriggerTypes.Normal) != 0)
            .ToList();

        int seen = 0;
        foreach (var (dx, dy, phase) in from way in new[] { (1, 0), (-1, 0) } from phase in Enumerable.Range(0, 6) select (way.Item1, way.Item2, phase)) // Whoever goes to the west counts for the square from the start of his step, to the east from the end
        {
            foreach (int number in crawlers)
            {
                for (byte i = 0; i < 96; i++)
                    game.Exchange.Raise(i == number ? new NpcOnEvent(i) : new NpcOffEvent(i), null);

                var somebody = game.State.Npcs[number];
                var (x, y) = At(somebody);
                if (Enumerable.Range(1, 3).Any(k => ground.IsOccupied(x + dx * (k - 1), y + dy * (k - 1), x + dx * k, y + dy * k)))
                    continue;

                var deeds = new List<int>();
                int frame = 0;
                var listener = new AdHocComponent("deeds", c => c.On<TriggerChainEvent>(e =>
                {
                    if (e.Source.AssetId == somebody.Id && e.Source.Trigger == TriggerType.Normal)
                        deeds.Add(frame);
                }));
                game.Exchange.Attach(listener);
                game.Do($"party_jump {x + 3 * dx} {y + 3 * dy}");
                for (; frame < 360 && (deeds.Count == 0 || frame <= deeds[0] + 1); frame++) // The next picture is too early for a second one
                {
                    game.Exchange.Raise((frame + phase) % 6 < 3 ? new PartyMoveEvent(0, -1) : new PartyMoveEvent(1, 0), null); // So the party always turns and never walks
                    game.Exchange.Raise(new BeginFrameEvent(), null);
                    game.Exchange.Raise(new EngineUpdateEvent(1 / 60f), null);
                    game.Exchange.FlushQueuedEvents();
                }

                Assert.True(deeds.Count < 2, $"Twice, in the pictures {string.Join(", ", deeds)}: person {number} at {(x, y)}, going {(dx, dy)}, phase {phase}, seed {seed}"); // Now and then something is in his way
                listener.Remove();
                for (int i = 0; i < 3; i++) // He may have said something
                {
                    game.Exchange.Raise(new DismissMessageEvent(), null);
                    game.Run(0.2f);
                }

                game.Do("party_jump 20 20");
                seen += deeds.Count;
                break;
            }
        }

        Assert.True(seen > 4, $"{seen} with seed {seed}"); // By chance something is in the way of many of them. Out of 60 runs there were never less than five
    }

    [GameDataFact]
    public void PeopleAreInTheWay()
    {
        var game = Play("Map.TorontoBegin 31 76");
        var data = Data(game);
        var ground = game.Exchange.Resolve<IGround2D>();
        var collisions = game.Exchange.Resolve<ICollisionManager>();
        int tried = 0;
        for (int i = 0; i < data.Npcs.Count; i++)
        {
            var npc = game.State.Npcs[i];
            if (data.Npcs[i].Id.IsNone || game.State.IsNpcDisabled(MapId.None, (byte)i) || npc.MovementType != NpcMovement.Stationary)
                continue;

            Assert.True(ground.IsSomebodyAt(npc.X, npc.Y, null));
            Assert.False(ground.IsSomebodyAt(npc.X, npc.Y, npc));
            if (!collisions.IsOccupied(npc.X, npc.Y, npc.X, npc.Y) && npc.X > 2)
            {
                Assert.True(collisions.IsOccupied(npc.X - 1, npc.Y + 1, npc.X, npc.Y));
                tried++;
            }
        }

        Assert.True(tried > 0);
    }

    /// <summary>
    /// Large figures stand on two squares, so what happens on the one to the east happens as well (Execute_normal_map_events). Small
    /// ones only stand on one.
    /// </summary>
    [GameDataFact]
    public void TheSecondFootCounts()
    {
        var game = Play("Map.HunterClan 29 16");
        var map = (FlatMap)game.Exchange.Resolve<IMapManager>().Current;
        var zones = AllZones(Data(game)).Where(z => z?.Node != null && (z.Trigger & TriggerTypes.Normal) != 0).ToDictionary(z => (X: (int)z.X, Y: (int)z.Y));
        var alone = zones.Values.First(z => !zones.ContainsKey((z.X - 1, z.Y)) && z.Node.Event is not TeleportEvent);
        var seen = new List<(int, int)>();
        game.Exchange.Attach(new AdHocComponent("chains", x => x.On<TriggerChainEvent>(e => { if (e.Source.Trigger == TriggerType.Normal) seen.Add((e.Source.X, e.Source.Y)); })));
        game.Do($"party_jump {alone.X - 1} {alone.Y}");
        game.Exchange.Raise(new PlayerEnteredTileEvent(alone.X - 1, alone.Y), null);
        game.Run(0.1f);
        Assert.Contains((alone.X, alone.Y), seen);

        seen.Clear();
        game.Do($"party_jump {alone.X - 2} {alone.Y}");
        game.Exchange.Raise(new PlayerEnteredTileEvent(alone.X - 2, alone.Y), null);
        Assert.DoesNotContain((alone.X, alone.Y), seen);
        Assert.NotNull(map);
    }

    /// <summary>A quarter turn, a step, and where he goes: all of it is in the saved game, in the places where the original has it</summary>
    [GameDataFact]
    public void HuntersGoOnAfterLoading()
    {
        var (game, number, monster) = Meet("Map.Nakiridaani", 7);
        game.Run(2);
        Assert.Equal(number, monster.NpcMoveState.Number);
        Assert.Equal(1, monster.Unk29); // Hunts
        PartyRulesTests.WithSavedGame(game, () =>
        {
            var before = (At(monster), monster.OldX, monster.OldY, monster.MoveToX, monster.MoveToY, monster.FacingDirection, monster.Unk29);
            game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
            game.Exchange.FlushQueuedEvents();
            var after = game.State.Npcs[number];
            Assert.Equal(before, (At(after), after.OldX, after.OldY, after.MoveToX, after.MoveToY, after.FacingDirection, after.Unk29));
            game.Observer.Seen.Clear();
            Assert.True(RunUntil(game, 7, () => IsAttacked(game)));
        });
    }
}
