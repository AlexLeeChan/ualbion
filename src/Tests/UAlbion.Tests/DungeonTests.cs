using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.Tests;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>All 3D maps of the game: where can the party go, and what does it see?</summary>
[Collection(GameDataCollection.Name)]
public class DungeonTests(ITestOutputHelper output)
{
    sealed record Dungeon(MapData3D Data, LogicalMap3D Map, Collider3D Collider) : ICollisionManager
    {
        public bool IsOccupied(int fromX, int fromY, int toX, int toY) => Collider.IsOccupied(fromX, fromY, toX, toY);
        public bool IsTileBlocked(int tileX, int tileY, int collisionClass) => Collider.IsTileBlocked(tileX, tileY, collisionClass);
        public bool HitsObjectAt(float posX, float posZ, int collisionClass) => Collider.HitsObjectAt(posX, posZ, collisionClass);
        public bool IsInTheWay(float fromX, float fromZ, float toX, float toZ, int collisionClass) => Collider.IsInTheWay(fromX, fromZ, toX, toZ, collisionClass);
        public bool IsBlockedAt(float posX, float posZ, int collisionClass) => throw new NotSupportedException();
        public void Register(IMovementCollider collider) => throw new NotSupportedException();
        public void Unregister(IMovementCollider collider) => throw new NotSupportedException();
    }

    static List<Dungeon> LoadDungeons(IAssetManager assets)
    {
        var result = new List<Dungeon>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
        {
            if (assets.LoadMap(id) is not MapData3D data || assets.LoadLabyrinthData(data.LabDataId) is not { } lab)
                continue;

            var map = new LogicalMap3D(data, lab, new MapChangeCollection(), new MapChangeCollection());
            result.Add(new Dungeon(data, map, new Collider3D(map)));
        }

        Assert.True(result.Count > 50, $"{result.Count} maps");
        return result;
    }

    // Everywhere that an exit of some map leads to
    internal static ILookup<MapId, (int X, int Y)> FindEntrances(IAssetManager assets)
    {
        var result = new HashSet<(MapId Map, int X, int Y)>();
        foreach (var map in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(id => assets.LoadMap(id)).OfType<BaseMapData>())
        {
            MapId Target(TeleportEvent e) => e.MapId.IsNone ? map.Id : e.MapId;
            static bool isFixed(TeleportEvent e) => e.X > 0 && e.Y > 0 && e.ExitType is not (MapExitType.RelativeX or MapExitType.RelativeY or MapExitType.RelativeXY or MapExitType.EndSequence);
            foreach (var e in map.Events.Select(n => n.Event).OfType<TeleportEvent>())
                if (isFixed(e))
                    result.Add((Target(e), e.X, e.Y));

            // Shafts and the like keep the coordinates of the field where the events begin, others count from there
            for (int i = 0; i < map.Width * map.Height; i++)
            {
                var seen = new HashSet<IEventNode>();
                var todo = new Stack<IEventNode>();
                todo.Push(map.GetZone(i)?.Node);
                while (todo.TryPop(out var node))
                {
                    if (node == null || !seen.Add(node))
                        continue;

                    todo.Push(node.Next);
                    todo.Push((node as IBranchNode)?.NextIfFalse);
                    if (node.Event is not TeleportEvent e || isFixed(e) || e.ExitType == MapExitType.EndSequence)
                        continue;

                    var (x, y) = (i % map.Width, i / map.Width);
                    result.Add((Target(e),
                        e.ExitType is MapExitType.RelativeX or MapExitType.RelativeXY ? x + (sbyte)e.X : e.X > 0 ? e.X : x,
                        e.ExitType is MapExitType.RelativeY or MapExitType.RelativeXY ? y + (sbyte)e.Y : e.Y > 0 ? e.Y : y));
                }
            }
        }

        return result.ToLookup(e => e.Map, e => (e.X, e.Y));
    }

    /// <summary>
    /// The rules of the original written down a second time, in its units: whole centimetres from the south-west corner of the map.
    /// </summary>
    sealed class Original(MapData3D map, LabyrinthData lab)
    {
        readonly int _size = lab.EffectiveWallWidth;
        int Width => map.Width - 1;
        int Height => map.Height - 1;

        bool IsFree(int column, int row)
        {
            if (column < 1 || row < 1 || column > Width || row > Height)
                return false;

            int i = row * map.Width + column;
            const uint onFoot = 8;
            int content = map.Contents[i], floor = map.Floors[i], ceiling = map.Ceilings[i];
            return !(content > 100 && content - 101 < lab.Walls.Count && (lab.Walls[content - 101].Collision & onFoot) != 0
                || floor > 0 && floor <= lab.FloorAndCeilings.Count && (lab.FloorAndCeilings[floor - 1].Unk1 & onFoot) != 0
                || ceiling > 0 && ceiling <= lab.FloorAndCeilings.Count && (lab.FloorAndCeilings[ceiling - 1].Unk1 & onFoot) != 0);
        }

        (int Column, int Row) Field(int x, int z) => (x / _size + 1, Height - z / _size);

        // West, middle or east times south, middle or north
        (int, int) Part(int x, int z)
        {
            int edge = Math.Max(_size / 4, 50);
            int part(int c) => c % _size < edge ? -1 : c % _size < _size - edge ? 0 : 1;
            return (part(x), part(z));
        }

        public bool CanStep(int x, int z, int dx, int dz)
        {
            var (column, row) = Field(x + dx, z + dz);
            if (!IsFree(column, row))
                return false;

            var part = Part(x + dx, z + dz);
            var (east, north) = part;
            bool isNearWall = part switch
            {
                (0, 0) => false,
                (_, 0) => !IsFree(column + east, row),
                (0, _) => !IsFree(column, row - north),
                _ => !IsFree(column + east, row) || !IsFree(column, row - north) || !IsFree(column + east, row - north)
            };

            if (isNearWall)
            {
                if (Field(x, z) != (column, row) || Part(x, z) != part)
                    return false;
                if (dx * east > 0 || dz * north > 0)
                    return false;
            }

            return !IsInside(x + dx, z + dz);
        }

        /// <summary>Is a place inside of something solid?</summary>
        public bool IsInside(int x, int z)
        {
            var (column, row) = Field(x, z);
            int content = map.Contents[row * map.Width + column];
            if (content is 0 or > 100 || content > lab.ObjectGroups.Count)
                return false;

            // The groups are made for fields of 512 cm
            int sx = x % _size, sz = z % _size;
            int scale(int c) => _size > 512 ? c * (_size / 512) : c / (512 / _size);
            return lab.ObjectGroups[content - 1].SubObjects.Any(o =>
                o != null && o.ObjectInfoNumber < lab.Objects.Count && lab.Objects[o.ObjectInfoNumber] is { } info && (info.Collision & 8) != 0
                && sx >= scale(o.X) - info.MapWidth / 2 && sx < scale(o.X) + info.MapWidth / 2 && sz >= scale(o.Z) - info.MapWidth / 2 && sz < scale(o.Z) + info.MapWidth / 2);
        }
    }

    [GameDataFact]
    public void ThePartyGoesWhereTheOriginalLetsItGo()
    {
        const int positions = 8; // Per field and direction
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var entrances = FindEntrances(assets);
        var problems = new List<string>();
        int fields = 0, steps = 0;

        foreach (var dungeon in LoadDungeons(assets))
        {
            var lab = dungeon.Map.Labyrinth;
            var original = new Original(dungeon.Data, lab);
            int size = lab.EffectiveWallWidth, height = dungeon.Data.Height - 1, stride = (dungeon.Data.Width + 1) * positions;
            float margin = Collision3DStep.MarginFor(size);
            var visited = new HashSet<int>();
            var visitedFields = new HashSet<(int, int)>();
            var arrivals = entrances[dungeon.Data.Id].ToList();

            // Positions are in eighths of a field, 4 = the middle where the party arrives
            var todo = new Queue<(int X, int Y)>();
            foreach (var (x, y) in arrivals)
                if (visited.Add((y * positions + 4) * stride + x * positions + 4))
                    todo.Enqueue((x * positions + 4, y * positions + 4));

            while (todo.TryDequeue(out var p))
            {
                visitedFields.Add((p.X / positions, p.Y / positions));
                int ways = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0)
                            continue;

                        steps++;
                        int cm = size / positions; // One more, because the two count from opposite sides, and a border can only belong to one of them
                        var position = new Vector2(p.X * cm + 1, p.Y * cm + 1) / size;
                        bool isPossible = Collision3DStep.IsAllowed(dungeon, position.X, position.Y, dx / (float)positions, dy / (float)positions, margin, 0);
                        int ox = (p.X - positions) * cm + 1, oz = (height + 1) * size - p.Y * cm - 1;
                        bool expected = original.CanStep(ox, oz, dx * cm, -dy * cm);
                        // Whoever arrives inside of something gets out with one long step in the original, with many short ones here
                        if (isPossible != expected && problems.Count < 50 && !(isPossible && original.IsInside(ox, oz)))
                            problems.Add($"{dungeon.Data.Id} at {position} to {dx},{dy}: {isPossible}, the original says {expected}");

                        if (!isPossible)
                            continue;

                        ways++;
                        var next = (X: p.X + dx, Y: p.Y + dy);
                        if (visited.Add(next.Y * stride + next.X))
                            todo.Enqueue(next);
                    }
                }

                if (ways == 0)
                    problems.Add(FormattableString.Invariant($"{dungeon.Data.Id}: locked in at {p.X / (float)positions}, {p.Y / (float)positions}"));
            }

            fields += visitedFields.Count;
            output.WriteLine($"{dungeon.Data.Id}: {arrivals.Count} entrances, {visitedFields.Count} fields, {visited.Count} positions");
        }

        output.WriteLine($"{fields} fields, {steps} steps");
        Assert.True(fields > 10000);

        // This exit (event 313) leads into a wall, but no field, person or other event ever sets it off
        Assert.Equal([$"{(MapId)Base.Map.Drinno3}: locked in at 12.5, 8.5"], problems);
    }

    [GameDataFact]
    public void AllSymbolsOfTheAutomapExist()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        foreach (var dungeon in LoadDungeons(assets))
        {
            var (data, lab) = (dungeon.Data, dungeon.Map.Labyrinth);
            Assert.All(data.AutomapGraphics ?? [], s => Assert.InRange(s, (byte)0, (byte)AutomapSymbol.Event));
            Assert.All(lab.Walls, w => Assert.InRange(w.AutoGfxType, (byte)0, (byte)AutomapSymbol.Event));
            Assert.All(data.Automap, p => Assert.InRange(p.Direction, (byte)0, (byte)3));
        }

        foreach (var set in new[] { Base.AutomapTiles.Set1, Base.AutomapTiles.Set2 })
            Assert.Equal(576 + 46 + 2 + 8, assets.LoadTexture((SpriteId)set).Regions.Count);
    }

    static HeadlessGame Play(string start)
    {
        var game = new HeadlessGame(true);
        game.Do(start);
        game.Run(0.5f);
        game.Observer.Errors.Clear();
        return game;
    }

    static DungeonMap Current(HeadlessGame game) => (DungeonMap)game.Exchange.Resolve<IMapManager>().Current;
    static Vector3 Position(HeadlessGame game) => game.Party.Leader.GetPosition();
    static (int, int) Field(HeadlessGame game) => ((int)Position(game).X, (int)Position(game).Z);

    internal static void Hold(HeadlessGame game, string key, float seconds)
    {
        const float frame = 1 / 30.0f;
        for (float t = 0; t < seconds; t += frame)
        {
            game.Exchange.Raise(new BeginFrameEvent(), null);
            game.Exchange.Raise(Event.Parse(key, out var error) ?? throw new FormatException(error), null);
            game.Exchange.Raise(new EngineUpdateEvent(frame), null);
        }
    }

    [GameDataFact]
    public void AWalkThroughJirinaar()
    {
        var game = Play("new_game Map.Jirinaar 45 54");
        game.Do("party_turn North");
        Assert.Equal(new Vector3(45.5f, 0, 54.5f), Position(game) with { Y = 0 }); // In the middle of the field

        Hold(game, "party_move_3d 0 1", 3); // 3.24 fields per second
        Assert.Equal(54.5f - 3 * 3.24f, Position(game).Z, 0.2f);
        Hold(game, "party_move_3d 0 -1", 3);
        Assert.Equal(54.5f - 3 * 3.24f + 3 * 1.95f, Position(game).Z, 0.2f);

        // A quarter turn, then on until something is in the way
        game.Do("party_turn_3d 90");
        game.Run(1);
        Assert.Equal(Direction.East, Current(game).PartyDirection);
        Hold(game, "party_move_3d 0 1", 30);
        var end = Position(game);
        Hold(game, "party_move_3d 0 1", 1);
        Assert.Equal(end, Position(game));
    }

    [GameDataFact]
    public void MapKnowledgeIsKeptInTheSavedGame()
    {
        var game = Play("new_game Map.Jirinaar 45 54");
        var id = new AutomapId(110);
        var before = game.State.Automaps[id].ToArray();
        Assert.Contains(before, b => b != 0); // It has a look when it arrives
        game.Do("party_turn North");
        Hold(game, "party_move_3d 0 1", 3);
        var after = game.State.Automaps[id].ToArray();
        Assert.Equal((90 * 70 + 7) / 8, after.Length);
        Assert.True(Enumerable.Range(0, before.Length).All(i => (before[i] & ~after[i]) == 0));
        Assert.NotEqual(before, after);

        var other = Play("new_game Map.TorontoBegin 31 76");
        Assert.True(other.State.Automaps.TryGetValue(id, out var none) == false || none.All(b => b == 0) || !none.SequenceEqual(after));
    }

    /// <summary>In a wide window one sees what is beside the picture of a fight</summary>
    [GameDataFact]
    public void AFightInADungeonIsInFrontOfBlack()
    {
        var game = new HeadlessGame(true);
        var background = new List<SetClearColourEvent>();
        game.Exchange.Attach(new AdHocComponent("background", x => x.On<SetClearColourEvent>(background.Add)));
        game.Do("new_game Map.Jirinaar 45 54");
        game.Run(0.5f);
        var sky = ((MockGameFactory)game.Exchange.Resolve<Core.Visual.ICoreFactory>()).Sky;
        var before = (background[^1].Red, background[^1].Green, background[^1].Blue);
        Assert.NotEqual((0, 0, 0), before);

        // Below the sky, where there is no ground, one sees an entry of the palette. It stayed as bright as by day in the night
        var labyrinth = game.Assets.LoadLabyrinthData(((Formats.Assets.Maps.MapData3D)game.Exchange.Resolve<IMapManager>().Current.MapData).LabDataId);
        Assert.InRange(labyrinth.BackgroundColour, (byte)1, (byte)191); // Those get dark
        Assert.Equal(labyrinth.BackgroundColour, sky.Placement.Colour);

        game.Exchange.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon), null);
        game.Run(1);
        Assert.Equal(SceneId.Combat, game.Scene);
        Assert.Equal((0, 0, 0), (background[^1].Red, background[^1].Green, background[^1].Blue));
        Assert.False(sky.IsVisible);

        game.Exchange.Raise(new EndCombatEvent(CombatResult.Victory), null);
        game.Run(1);
        Assert.Equal(SceneId.World3D, game.Scene);
        Assert.Equal(before, (background[^1].Red, background[^1].Green, background[^1].Blue));
        Assert.True(sky.IsVisible);
    }

    [GameDataFact]
    public void TheAutomapIsAScreenOfItsOwn()
    {
        var game = Play("new_game Map.Jirinaar 45 54");
        var clock = game.Exchange.Resolve<IClock>();
        Assert.True(clock.IsRunning);
        var background = new List<SetClearColourEvent>();
        game.Exchange.Attach(new AdHocComponent("background", x => x.On<SetClearColourEvent>(background.Add)));
        Assert.Equal(40, game.Exchange.Resolve<Core.Visual.ICameraProvider>().Camera.NearDistance); // The original draws nothing that is closer
        var sky = ((MockGameFactory)game.Exchange.Resolve<Core.Visual.ICoreFactory>()).Sky;
        Assert.True(sky.IsVisible);
        game.Do("show_automap");
        Assert.Equal((0, 0, 0), (background[^1].Red, background[^1].Green, background[^1].Blue)); // Beside the parchment
        Assert.False(sky.IsVisible);
        Assert.Equal(SceneId.Automap, game.Scene);
        Assert.False(clock.IsRunning);

        // The party has found the city gate. From there it can go back to it from anywhere
        var automapper = game.Exchange.Resolve<IAutomapper>();
        var map = automapper.Compose();
        Assert.False(automapper.Travel(25, 9)); // Not known yet
        var name = string.Concat(automapper.Describe(AutomapSymbol.GotoPoint, 45, 54).GetBlocks().Select(b => b.Text));
        output.WriteLine(name);
        Assert.NotEqual("Stadttor", name); // That's what the authors called it
        Assert.InRange(name.Length, 3, 40);
        Assert.NotNull(map);
        game.Do("show_automap");
        game.Do("teleport Map.Jirinaar 45 48 North");
        game.Do("show_automap");
        Assert.True(automapper.Travel(45, 54));
        Assert.Equal(SceneId.World3D, game.Scene);
        Assert.NotEqual((0, 0, 0), (background[^1].Red, background[^1].Green, background[^1].Blue));
        Assert.True(sky.IsVisible);
        Assert.True(clock.IsRunning);
        Assert.Equal((45, 54), Field(game));
        Assert.Equal(Direction.South, Current(game).PartyDirection);
    }

    [GameDataFact]
    public void OnlyMagicShowsTrapsAndPeople()
    {
        // Everything is known here. No map of the game marks a trap, so the test does it
        var game = Play("new_game Map.Kenget6 3 23");
        var mapId = new MapId(159);
        var data = (MapData3D)game.Assets.LoadMap(mapId);
        var bytes = Enumerable.Repeat((byte)0xff, ((data.Width - 1) * (data.Height - 1) + 7) / 8).ToArray();
        game.State.Automaps[new AutomapId(159)] = bytes;
        game.Do("load_map Map.TorontoBegin");
        game.Do("teleport Map.Kenget6 3 23");
        var automapper = game.Exchange.Resolve<IAutomapper>();
        var graphics = ((MapData3D)Current(game).MapData).AutomapGraphics;
        for (int i = 0; i < data.Width * data.Height; i++)
            if (data.GetZone(i) is { Node: not null } zone && zone.Chain < graphics.Length)
                graphics[zone.Chain] = (byte)AutomapSymbol.Trap;

        int count(AutomapPicture map, AutomapSymbol symbol) =>
            Enumerable.Range(0, map.Width * map.Height).Count(i => map.Find(i % map.Width * 8, i / map.Width * 8) is var f && f.Symbol == symbol);

        var plain = automapper.Compose();
        game.Do("reveal_automap");
        var magic = automapper.Compose();
        Assert.Equal(0, count(plain, AutomapSymbol.Trap));
        Assert.Equal(0, count(plain, AutomapSymbol.Monster));
        Assert.True(count(magic, AutomapSymbol.Monster) > 0);
        Assert.True(count(magic, AutomapSymbol.Trap) > 0);
    }

    /// <summary>The spell shows people, monsters and traps, but no field where the party hasn't been</summary>
    [GameDataFact]
    public void MapViewDoesntExploreTheMap()
    {
        var game = Play("new_game Map.Jirinaar 45 54");
        game.Exchange.Raise(new FastClockEvent(1), null); // Looks around
        var id = new AutomapId(((MapId)Base.Map.Jirinaar).Id);
        var before = game.State.Automaps[id].ToArray();
        var plain = game.Exchange.Resolve<IAutomapper>().Compose();
        game.Do("add_party_member PartyMember.Harriet");
        var harriet = (Formats.Assets.Sheets.CharacterSheet)game.State.GetSheet(Base.PartySheet.Harriet);
        int points = harriet.Magic.SpellPoints.Current;
        game.Do(new Game.Magic.CastPartySpellEvent(Base.PartyMember.Harriet, Base.Spell.MapView));
        Assert.Equal(points - 8, harriet.Magic.SpellPoints.Current);
        Assert.Equal(SceneId.Automap, game.Scene);
        Assert.Equal(before, game.State.Automaps[id]);
        int known = before.Sum(x => BitOperations.PopCount(x));
        Assert.InRange(known, 1, before.Length * 4);

        // The next time it is an ordinary map again
        game.Do("show_automap");
        game.Do("show_automap");
        Assert.NotNull(plain);
        Assert.Equal(before, game.State.Automaps[id]);
    }

    /// <summary>In the original a picture that takes long makes a long step. When the hour strikes, it carries the party through a wall.</summary>
    [GameDataFact]
    public void NobodyGetsThroughAWallWhenThePictureStops()
    {
        var game = Play("new_game Map.Jirinaar 56 65");
        game.Do("party_turn East");
        for (int i = 0; i < 20; i++)
        {
            game.Exchange.Raise(new BeginFrameEvent(), null);
            game.Exchange.Raise(Event.Parse("party_move_3d 0 2.5", out _), null);
            game.Exchange.Raise(new EngineUpdateEvent(5), null);
        }

        Assert.Equal((56, 65), Field(game));
        Assert.Equal(56.75f, Position(game).X, 0.03f);
    }

    [GameDataFact]
    public void ExitsWithoutCoordinatesKeepThem()
    {
        var game = Play("new_game Map.Jirinaar 45 54");
        game.Do("teleport Map.Jirinaar 0 50");
        Assert.Equal((45, 50), Field(game));
        game.Do(new TeleportEvent(MapId.None, 0, 0, Direction.East, 255, 0));
        Assert.Equal((45, 50), Field(game));
        Assert.Equal(Direction.East, Current(game).PartyDirection);
        Assert.Equal("Map.Jirinaar", Current(game).MapId.ToString());
    }

    [GameDataFact]
    public void DisabledPeopleArentThere()
    {
        var game = Play("new_game Map.Jirinaar 45 54");
        var bodies = game.Exchange.Resolve<INpcBodies>();
        var person = bodies.All.First(x => x.IsPresent);
        game.Do($"npc_off {person.Number}");
        game.Run(0.1f);
        Assert.False(person.IsPresent);
        game.Do($"npc_on {person.Number}");
        Assert.True(person.IsPresent);
    }

    [GameDataFact]
    public void MonstersComeAndAttack()
    {
        // All monsters of all maps that are on the hunt: put the party in front of them
        var game = Play("new_game Map.Drinno 10 32");
        int hunters = 0, fights = 0, beaten = 0;
        foreach (var name in new[] { "Map.144", "Map.145", "Map.146", "Map.147", "Map.151" })
        {
            var data = (MapData3D)game.Assets.LoadMap(MapId.Parse(name));
            for (int i = 0; i < data.Npcs.Count && hunters < 12; i++)
            {
                var npc = data.Npcs[i];
                if (npc.Id.IsNone || npc.Type != NpcType.Monster || npc.Movement != NpcMovement.ChaseParty || game.State.IsNpcDisabled(data.Id, (byte)i))
                    continue;

                game.Observer.Seen.Clear();
                var start = npc.Waypoints[0];
                game.Do($"teleport {name} {start.X} {start.Y}");
                game.Run(0.2f);
                hunters++;
                if (game.Observer.Seen.OfType<EncounterEvent>().Any())
                    fights++;
                else
                    output.WriteLine($"{name}, number {i} at {start.X} {start.Y} does not attack at once");

                // Whoever is beaten is gone for good. Sometimes a second one is quicker and has to be beaten first
                for (int turn = 0; turn < 3 && !game.State.IsNpcDisabled(MapId.None, (byte)i); turn++)
                {
                    game.Do("end_combat Victory");
                    game.Run(turn == 0 ? 0.2f : 15);
                }

                if (game.State.IsNpcDisabled(MapId.None, (byte)i))
                    beaten++;
                game.Do("load_map Map.TorontoBegin");
            }
        }

        output.WriteLine($"{fights} of {hunters}, {beaten} beaten");
        Assert.True(hunters > 0);
        Assert.Equal(hunters, fights);
        Assert.Equal(hunters, beaten);
    }
}
