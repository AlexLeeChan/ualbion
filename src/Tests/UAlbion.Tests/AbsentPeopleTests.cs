using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.State;
using Direction = UAlbion.Formats.Direction;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Whoever is switched off on a 2D map can't be seen either. Works with the real maps.</summary>
[Collection(GameDataCollection.Name)]
public class AbsentPeopleTests
{
    static List<string> SeenPeople(HeadlessGame game) => ConversationPlayer
        .Descendants((Component)game.Exchange.Resolve<ISceneManager>().ActiveScene)
        .OfType<MapSprite>()
        .Select(x => (AssetId)(SpriteId)x.Id)
        .Where(x => x.Type is AssetType.NpcLargeGfx or AssetType.NpcSmallGfx)
        .Select(x => x.ToString())
        .Order()
        .ToList();

    static List<string> PresentPeople(HeadlessGame game)
    {
        var map = (BaseMapData)game.Exchange.Resolve<IMapManager>().Current.MapData;
        return Enumerable.Range(0, map.Npcs.Count)
            .Where(i => !map.Npcs[i].IsUnused && !game.State.IsNpcDisabled(MapId.None, (byte)i) && game.State.Npcs[i] is not { X: 0, Y: 0 })
            .Select(i => ((AssetId)game.State.Npcs[i].SpriteOrGroup).ToString())
            .Order()
            .ToList();
    }

    /// <summary>In the scene with Tom's awakening he and Rainer are played by two others. They stayed beside the real ones</summary>
    [GameDataFact]
    public void NobodyIsThereTwiceAfterTheAwakening()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.HunterClan 72 34");
        Assert.Contains("NpcLargeGfx.Rainer2", SeenPeople(game)); // The scene goes on
        var events = game.Exchange.Resolve<IEventManager>();
        game.Finish(() => events.Contexts.Count == 0, "the awakening");
        game.Run(0.5f);
        Assert.DoesNotContain("NpcLargeGfx.Tom", SeenPeople(game));
        Assert.DoesNotContain("NpcLargeGfx.Rainer2", SeenPeople(game));
        Assert.Equal(PresentPeople(game), SeenPeople(game));
    }

    [GameDataFact]
    public void PeopleAppearAndDisappearAtOnce()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.Nakiridaani 60 60");
        game.Run(1);
        Assert.Equal(PresentPeople(game), SeenPeople(game));
        var before = SeenPeople(game);

        for (byte i = 0; i < 96; i++)
            game.Exchange.Raise(new NpcOffEvent(i), null);
        game.Run(0.5f);
        Assert.Empty(SeenPeople(game));

        // Scenes put people on their places before they switch them on
        for (byte i = 0; i < 96; i++)
        {
            game.Exchange.Raise(new NpcJumpEvent(i, 60, 62), null);
            game.Exchange.Raise(new NpcTurnEvent(i, Direction.West), null);
        }

        Assert.Empty(SeenPeople(game));
        game.Run(0.5f);
        Assert.Empty(SeenPeople(game));

        for (byte i = 0; i < 96; i++)
            game.Exchange.Raise(new NpcOnEvent(i), null);
        game.Run(0.5f);
        Assert.Equal(PresentPeople(game), SeenPeople(game));
        Assert.True(SeenPeople(game).Count >= before.Count && before.Count > 0);
    }
}
