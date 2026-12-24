using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Base;
using UAlbion.Config;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>Events put things into dungeons and take them away, e.g. a fire</summary>
[Collection(GameDataCollection.Name)]
public class DungeonThingsTests(ITestOutputHelper output)
{
    static HeadlessGame Enter(MapId map, int x, int y)
    {
        var game = new HeadlessGame(true);
        game.Exchange.Raise(new NewGameEvent(map, (ushort)x, (ushort)y), null);
        game.Exchange.FlushQueuedEvents();
        for (byte i = 0; i < 96; i++) // No fights here
            game.Exchange.Raise(new NpcOffEvent(i), null);

        game.Observer.Errors.Clear();
        return game;
    }

    // Everything that stands around, without the people
    static List<(MapObjectId Id, Vector3 Position)> Things(HeadlessGame game)
    {
        var all = ConversationPlayer.Descendants((Component)game.Exchange.Resolve<ISceneManager>().GetScene(SceneId.World3D)).ToList();
        var people = all.OfType<Npc3D>().SelectMany(ConversationPlayer.Descendants).ToHashSet();
        return all.OfType<MapObject>()
            .Where(x => !people.Contains(x))
            .Select(x => (x.Id, x.InitialPosition))
            .OrderBy(x => (x.InitialPosition.Z, x.InitialPosition.X, x.InitialPosition.Y, x.Id.Id))
            .ToList();
    }

    static List<(MapObjectId Id, Vector3 Position)> ThingsAt(HeadlessGame game, int x, int y)
    {
        var size = game.Exchange.Resolve<IMapManager>().Current.TileSize;
        return Things(game).Where(t => (int)(t.Position.X / size.X) == x && (int)(t.Position.Z / size.Z) == y).ToList();
    }

    [GameDataFact]
    public void TheFireInDrinnoGoesOutAtOnce()
    {
        var game = Enter(new MapId(144), 32, 8);
        var burning = ThingsAt(game, 32, 7);
        Assert.NotEmpty(burning);

        game.Exchange.Raise(new ChangeItemEvent((TargetId)PartyMember.Tom, Item.BucketOfWater, NumericOperation.AddAmount, 1), null);
        UseItemTests.Use(game, 32, 7, Item.BucketOfWater);
        for (int i = 0; i < 10; i++)
        {
            game.Exchange.Raise(new DismissMessageEvent(), null);
            game.Run(0.2f);
        }

        Assert.Empty(ThingsAt(game, 32, 7).Intersect(burning));
    }

    /// <summary>One lever of the data works on another map. The place with the same coordinates on this one stays as it is.</summary>
    [GameDataFact]
    public void ALeverOfAnotherMap()
    {
        var game = Enter(new MapId(153), 5, 5);
        var far = new MapId(152);
        MapData3D data() => (MapData3D)game.Exchange.Resolve<IMapManager>().Current.MapData;
        byte wall() => data().Contents[25 * data().Width + 3];
        var here = wall();
        var lever = data().Events.Select(x => x.Event).OfType<ChangeIconEvent>().Single(x => x.MapId == far);
        Assert.NotEqual(lever.Value, here);

        game.Exchange.Raise(lever, null);
        Assert.Equal(here, wall());
        game.Exchange.Raise(new LoadMapEvent(far) { IsSavedGame = true }, null);
        Assert.Equal((byte)lever.Value, wall());
        Assert.Empty(game.Observer.Errors);
    }

    // Where events of this map put something, and what
    static HashSet<(int X, int Y, ushort Value)> FindChanges(MapData3D data)
    {
        var result = new HashSet<(int, int, ushort)>();
        for (int i = 0; i < data.Width * data.Height; i++)
        {
            if (data.GetZone(i) is not { Node: { } first } zone)
                continue;

            var seen = new HashSet<IEventNode>();
            var todo = new Stack<IEventNode>([first]);
            while (todo.TryPop(out var node))
            {
                if (node == null || !seen.Add(node))
                    continue;

                todo.Push(node.Next);
                if (node is IBranchNode branch)
                    todo.Push(branch.NextIfFalse);

                if (node.Event is not ChangeIconEvent { ChangeType: IconChangeType.Wall } e || !e.MapId.IsNone && e.MapId != data.Id)
                    continue;

                bool isRelative = e.Scope is EventScope.RelPerm or EventScope.RelTemp;
                result.Add(isRelative ? (zone.X + e.X, zone.Y + e.Y, e.Value) : (e.X, e.Y, e.Value));
            }
        }

        return result;
    }

    /// <summary>All changes of the data. What can be seen then is what somebody sees who arrives later.</summary>
    [GameDataFact]
    public void WhatEventsPutAndTakeAwayIsSeenAtOnce()
    {
        int maps = 0, count = 0, visible = 0;
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x).ToList())
        {
            if (HeadlessGame.LoadAssets().Resolve<Formats.IAssetManager>().LoadMap(id) is not MapData3D data || FindChanges(data) is not { Count: > 0 } changes)
                continue;

            var game = Enter(Map.TorontoBegin, 31, 76);
            game.Exchange.Raise(new LoadMapEvent(id) { IsSavedGame = true }, null); // Without the events of somebody who arrives
            var map = game.Exchange.Resolve<IMapManager>();
            var labyrinth = game.Assets.LoadLabyrinthData(data.LabDataId);
            maps++;
            foreach (var (x, y, value) in changes)
            {
                var old = ThingsAt(game, x, y);
                game.Exchange.Raise(new ChangeIconEvent((short)x, (short)y, EventScope.AbsPerm, IconChangeType.Wall, value, ChangeIconLayers.None, MapId.None), null);
                var now = ThingsAt(game, x, y);
                var expected = value > 0 && value <= labyrinth.ObjectGroups.Count && value < 100
                    ? labyrinth.ObjectGroups[value - 1].SubObjects.Count(s => s != null && labyrinth.Objects[s.ObjectInfoNumber] is { Id.IsNone: false })
                    : 0;
                Assert.True(expected == now.Count, $"{id} {x},{y} = {value}: {now.Count} things instead of {expected}");
                count++;
                visible += old.SequenceEqual(now) ? 0 : 1;
            }

            var seen = Things(game);
            game.Exchange.Raise(new LoadMapEvent(Map.TorontoBegin) { IsSavedGame = true }, null);
            game.Exchange.Raise(new LoadMapEvent(id) { IsSavedGame = true }, null);
            Assert.Equal(id, map.Current.MapId);
            Assert.True(seen.SequenceEqual(Things(game)), $"{id}: {seen.Count} things, then {Things(game).Count}");
            Assert.Empty(game.Observer.Errors);
        }

        output.WriteLine($"{count} changes on {maps} maps, {visible} of them of things");
        Assert.True(maps > 25, $"{maps} maps");
        Assert.True(visible > 100, $"{visible} changes");
    }
}
