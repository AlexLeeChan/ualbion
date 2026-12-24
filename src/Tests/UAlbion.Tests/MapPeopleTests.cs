using System;
using System.IO;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>What our saved games say about the people of the map. The original goes on with exactly that.</summary>
[Collection(GameDataCollection.Name)]
public class MapPeopleTests
{
    static HeadlessGame Enter(Base.Map map, int x, int y)
    {
        var game = new HeadlessGame(true);
        game.Exchange.Raise(new NewGameEvent(map, (ushort)x, (ushort)y), null);
        return game;
    }

    static (int Id, uint Offset)[] Walks(HeadlessGame game) => game.State.Npcs
        .Select((x, i) => (Id: i, Offset: x?.WaypointDataOffset ?? 0))
        .Where(x => x.Offset != 0)
        .ToArray();

    /// <summary>These numbers are the same in saved games of the original</summary>
    [GameDataFact]
    public void TheBeginningOfAWalkIsKnownTest()
    {
        var game = Enter(Base.Map.TorontoBegin, 31, 76);
        Assert.Equal([(2, 84116), (8, 86428), (10, 88734), (12, 91040), (14, 93346), (22, 95664)], Walks(game));
    }

    [GameDataFact]
    public void OlderGamesAreRepairedTest()
    {
        var game = Enter((Base.Map)114, 41, 22); // Rejira and one more
        game.Run(1);
        var expected = Walks(game);
        Assert.Equal([(0, 53586), (14, 55916)], expected);

        foreach (var npc in game.State.Npcs.Where(x => x != null))
            npc.WaypointDataOffset = 0;

        Assert.True(game.State.CanSave);
        PartyRulesTests.WithSavedGame(game, () =>
        {
            game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
            game.Run(1);
            Assert.Equal(expected, Walks(game));
        });
    }

    /// <summary>In dungeons it's the same, for the patrols of monsters</summary>
    [GameDataFact]
    public void WalksInDungeonsTest()
    {
        var map = new HeadlessGame().Assets.LoadMap(Base.Map.Drinno2);
        Assert.Equal(MapType.ThreeD, map.MapType);
        Assert.Equal([10870u, 13174u, 15478u, 17782u, 20086u, 22390u], ((BaseMapData)map).Npcs.Where(x => x.WaypointOffset != 0).Select(x => x.WaypointOffset));
    }

    [GameDataFact]
    public void WalksAreSavedWhereTheOriginalLooksTest()
    {
        var bytes = Save(new NpcState { Id = new NpcSheetId(AssetType.NpcSheet, 1), WaypointDataOffset = 84116 });
        Assert.Equal(128, bytes.Length);
        Assert.Equal(84116, BitConverter.ToInt32(bytes, 0x1f));
    }

    static byte[] Save(NpcState state)
    {
        using var stream = new MemoryStream();
        using (var s = UAlbion.Formats.AlbionSerdes.CreateWriter(stream))
            NpcState.Serdes(0, state, (MapType.TwoD, AssetMapping.Global), s);
        return stream.ToArray();
    }

    /// <summary>
    /// The original walks to the place that is written there, whoever stands still included. At 0, 0 nobody ever saw them again.
    /// </summary>
    [GameDataFact]
    public void PeopleStayWhereTheyStandTest()
    {
        var game = Enter(Base.Map.TorontoBegin, 31, 76);
        var map = (BaseMapData)game.Assets.LoadMap(Base.Map.TorontoBegin);
        int count = 0;
        for (int i = 0; i < map.Npcs.Count; i++)
        {
            if (map.Npcs[i].Id.IsNone || map.Npcs[i].Movement is not NpcMovement.Stationary)
                continue;

            var npc = game.State.Npcs[i];
            var expected = (npc.X, npc.Y);
            Assert.NotEqual((0, 0), expected);
            Assert.Equal(expected, (npc.OldX, npc.OldY));
            Assert.Equal(expected, (npc.MoveToX, npc.MoveToY));
            count++;
        }

        Assert.True(count >= 3);
    }
}
