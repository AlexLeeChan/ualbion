using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Who has written a saved game, what becomes of the changed fields in it, and games that are newer than the program</summary>
[Collection(GameDataCollection.Name)]
public class SaveFormatTests
{
    static readonly MapId Drinno = Base.Map.Drinno2D, Before = Base.Map.OldFormerBuilding, Afterwards = Base.Map.OldFormerBuildingPostFight, Toronto = Base.Map.TorontoBegin;
    static string SavePath(HeadlessGame game) => game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{PartyRulesTests.SaveSlot}");

    static HeadlessGame Begin()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Finish(() => game.State.CanSave, "the beginning");
        game.Observer.Errors.Clear();
        return game;
    }

    static IAssetManager Assets => HeadlessGame.LoadAssets().Resolve<IAssetManager>();
    static void Add(MapChangeCollection list, MapId map, int place, int value) => list.Update(map, 50, (byte)place, IconChangeType.Chain, default, (ushort)value);
    static int[] Values(MapChangeCollection list) => list.Where(x => x.ChangeType == IconChangeType.Chain).Select(x => (int)x.Value).ToArray();

    // ------------------------------------------------------------------ money

    /// <summary>What lies there after a fight can be more than somebody can carry. A part of it that was put back wrapped around</summary>
    [Fact]
    public void ALargePileOfMoney()
    {
        ItemSlot Pile(InventoryType type, int amount) { var x = new ItemSlot(new InventorySlotId(new InventoryId(type, 1), ItemSlotId.Gold)); x.Set(AssetId.Gold, (ushort)amount); return x; }
        var (hand, pile) = (Pile(InventoryType.Temporary, 29659), Pile(InventoryType.CombatLoot, 35005));
        pile.TransferFrom(hand, null, _ => null);
        Assert.Equal((64664, 0), (pile.Amount, hand.Amount));

        hand = Pile(InventoryType.Temporary, 29659);
        pile.TransferFrom(hand, null, _ => null);
        Assert.Equal((ushort.MaxValue - 1, 64664 + 29659 - ushort.MaxValue + 1), (pile.Amount, hand.Amount)); // The largest number means as many as one likes

        foreach (var (there, room) in new[] { (30000, 2767), (32767, 0), (40000, 0) }) // Only a mistake makes it that large
        {
            (hand, pile) = (Pile(InventoryType.Temporary, 5000), Pile(InventoryType.Player, there));
            pile.TransferFrom(hand, null, _ => null);
            Assert.Equal((there + room, 5000 - room), (pile.Amount, hand.Amount));
        }
    }
}

static class SavedGameExtensions
{
    public static SavedGame With(this SavedGame save, int mark)
    {
        save.Mark = mark;
        return save;
    }
}
