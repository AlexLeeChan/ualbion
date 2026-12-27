using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>"Use item" in the menu of the map. Works with the real maps.</summary>
[Collection(GameDataCollection.Name)]
public class UseItemTests
{
    /// <summary>
    /// As nobody walks around with something in his hand, the map asks for it. Returns the things that were offered.
    /// </summary>
    internal static string[] Use(HeadlessGame game, int x, int y, ItemId? item)
    {
        game.Exchange.Raise(new TriggerMapTileEvent(TriggerType.UseItem, x, y), null);
        Assert.Single(game.Windows.OfType<ItemPromptDialog>());

        var things = ItemPromptEvent.ForThingsOf(game.Party.Leader.Effective.Inventory, new StringId((TextId)Base.SystemText.MapPopup_UseWhichItem)).Options;
        if (item == null)
            game.Exchange.Raise(new CloseWindowEvent(), null);
        else
            game.Exchange.Raise(new RespondEvent(things.ToList().FindIndex(o => o.Slot.Item == item) + 1), null);

        Assert.Empty(game.Windows.OfType<ItemPromptDialog>());
        game.Run(1);
        return things.Select(o => o.Slot.Item.ToString()).ToArray();
    }

    static HeadlessGame StandOn(Base.Map map, int x, int y, params Base.Item[] items)
    {
        var game = new HeadlessGame(true);
        game.Exchange.Raise(new NewGameEvent(map, (ushort)x, (ushort)y), null);
        game.Run(1);
        foreach (var item in items)
            game.Exchange.Raise(new ChangeItemEvent((TargetId)Base.PartyMember.Tom, item, NumericOperation.AddAmount, 1), null);
        game.Observer.Texts.Clear();
        return game;
    }

    static int Count(HeadlessGame game, ItemId item) => game.State.GetSheet(Base.PartySheet.Tom).Inventory.EnumerateAll().Count(x => x.Item == item);

    [GameDataFact]
    public void SomethingIsUsedOnTheMapTest()
    {
        var game = StandOn(Base.Map.DeviceMakerDungeon2D, 65, 200, Base.Item.BucketOfWater, Base.Item.Rope);

        var wrong = string.Concat(game.Exchange.Resolve<ITextFormatter>().Format(Base.SystemText.MapPopup_ThisItemDoesntWorkHere).GetBlocks().Select(x => x.Text));
        Use(game, 64, 200, null);
        Assert.Empty(game.Observer.Texts);

        Assert.Contains("Item.Rope", Use(game, 64, 200, Base.Item.Rope));
        Assert.Equal([wrong], game.Observer.Texts);
        Assert.Equal((1, 1), (Count(game, Base.Item.BucketOfWater), Count(game, Base.Item.Rope)));

        game.Observer.Texts.Clear();
        Use(game, 64, 200, Base.Item.BucketOfWater);
        Assert.DoesNotContain(wrong, game.Observer.Texts);
        Assert.Equal((0, 1), (Count(game, Base.Item.BucketOfWater), Count(game, Base.Item.Bucket4))); // Empty now
    }
}
