using System;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Input;
using UAlbion.Game.Scenes;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Buying from and selling to merchants, and what people leave behind who leave the party</summary>
[Collection(GameDataCollection.Name)]
public class TradeTests
{
    const int Yes = 1;
    const int No = 2;

    static readonly MerchantId Rejira = new(AssetType.Merchant, 101); // He asks for the full value
    const string RejiraShop = "Merchant 255 255 255 0 100 101";

    // An empty shop with a few things of our own
    static ServicePlayer OpenShop(string shop, params (Base.Item Item, int Amount)[] stock)
    {
        var player = new ServicePlayer("Drirr");
        player.SetGold(("Tom", 1000), ("Drirr", 0));
        foreach (var slot in player.Stock(Rejira).BackpackSlots)
            slot.Clear();

        for (int i = 0; i < stock.Length; i++)
        {
            var slot = player.Stock(Rejira).BackpackSlots[i];
            slot.Item = stock[i].Item;
            slot.Amount = (ushort)stock[i].Amount;
        }

        player.Visit(shop);
        Assert.True(player.IsScreenOpen);
        player.Clear();
        return player;
    }

    static int Count(ServicePlayer player, string name, ItemId item) => player.Trade.GetItemCount(player.Sheet(name).Inventory.Id, item);

    // ------------------------------------------------------------------ buying

    [GameDataFact]
    public void BuyingOneThingTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Dagger, 1)); // Worth 2.5
        player.Buy(Rejira, Base.Item.Dagger, No);
        Assert.Equal(0, Count(player, "Tom", Base.Item.Dagger));
        Assert.Equal(1000, player.Gold("Tom"));

        player.Buy(Rejira, Base.Item.Dagger, Yes);
        Assert.Empty(player.Offers); // There is only one
        Assert.Contains("2.5", player.Questions[^1]);
        Assert.Equal(["Shop_TheItemsHaveBeenBought"], player.Messages);
        Assert.Equal(1, Count(player, "Tom", Base.Item.Dagger));
        Assert.Equal(1000 - 25, player.Gold("Tom"));
        Assert.True(player.Stock(Rejira).IsEmpty);
    }

    [GameDataFact]
    public void BuyingSeveralThingsTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Arrow, 50), (Base.Item.Dagger, 3));
        int price = player.Data(Base.Item.Arrow).Value;
        player.Buy(Rejira, Base.Item.Arrow, 20, Yes);
        Assert.Equal([50], player.Offers);
        Assert.Equal(20, Count(player, "Tom", Base.Item.Arrow));
        Assert.Equal(30, player.Stock(Rejira).BackpackSlots[0].Amount);
        Assert.Equal(1000 - 20 * price, player.Gold("Tom"));

        player.Buy(Rejira, Base.Item.Arrow, 10, Yes); // On the same heap
        Assert.Equal(30, player.Slot("Tom", Base.Item.Arrow).Amount);

        player.Buy(Rejira, Base.Item.Dagger, 2, Yes); // These can't be put together
        Assert.Equal(2, player.Sheet("Tom").Inventory.BackpackSlots.Count(x => x.Item == Base.Item.Dagger && x.Amount == 1));
        Assert.Equal(1, player.Stock(Rejira).BackpackSlots[1].Amount);

        player.Buy(Rejira, Base.Item.Arrow, 0);
        Assert.Equal(30, player.Slot("Tom", Base.Item.Arrow).Amount);
    }

    [GameDataFact]
    public void TheNumberIsLimitedByGoldAndRoomTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Dagger, 30));
        player.SetGold(("Tom", 60), ("Drirr", 20)); // 25 each
        player.Buy(Rejira, Base.Item.Dagger, 0);
        Assert.Equal(3, player.Offers[^1]);

        player.SetGold(("Tom", 3000));
        for (int i = 0; i < 22; i++)
            player.Give("Tom", Base.Item.Sword); // Far too heavy, but nobody cares
        player.Buy(Rejira, Base.Item.Dagger, 2, Yes);
        Assert.Equal(2, player.Offers[^1]);

        player.Clear();
        player.Buy(Rejira, Base.Item.Dagger);
        Assert.Equal([player.Text(Base.SystemText.Shop_XHasNoSpaceLeft)], player.Hints);
        Assert.Equal((TextId)Base.SystemText.Shop_XHasNoSpaceLeft, player.Trade.WhyNotBuy(player.Stock(Rejira).BackpackSlots[0].Id));
    }

    [GameDataFact]
    public void ThereIsRoomOnTheHeapTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Arrow, 50));
        player.Give("Tom", Base.Item.Arrow, 95);
        for (int i = 0; i < 23; i++)
            player.Give("Tom", Base.Item.Sword);

        player.Buy(Rejira, Base.Item.Arrow, 4, Yes);
        Assert.Equal([4], player.Offers);
        Assert.Equal(99, player.Slot("Tom", Base.Item.Arrow).Amount);

        player.Slot("Tom", Base.Item.Arrow).Amount = 1;
        player.UseOriginalFaults();
        player.Clear();
        player.Buy(Rejira, Base.Item.Arrow);
        Assert.Equal([player.Text(Base.SystemText.Shop_XHasNoSpaceLeft)], player.Hints);
    }

    [GameDataFact]
    public void TooExpensiveTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Dagger, 1));
        player.SetGold(("Tom", 24));
        player.Buy(Rejira, Base.Item.Dagger);
        Assert.Equal([player.Text(Base.SystemText.Shop_ThisIsTooExpensive)], player.Hints);
        player.SetGold(("Tom", 20), ("Drirr", 5)); // Together they can
        player.Buy(Rejira, Base.Item.Dagger, Yes);
        Assert.Equal(1, Count(player, "Tom", Base.Item.Dagger));
    }

    [GameDataFact]
    public void SomeStocksNeverEndTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Arrow, ItemSlot.Unlimited));
        player.SetGold(("Tom", 30000));
        player.Buy(Rejira, Base.Item.Arrow, 120, Yes);
        Assert.Equal([255], player.Offers);
        Assert.Equal(120, Count(player, "Tom", Base.Item.Arrow));
        Assert.Equal(ItemSlot.Unlimited, player.Stock(Rejira).BackpackSlots[0].Amount);
    }

    [GameDataFact]
    public void NewThingsAreFullyChargedTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Fireblade, 1));
        player.SetGold(("Tom", 30000));
        player.Buy(Rejira, Base.Item.Fireblade, Yes);
        var data = player.Data(Base.Item.Fireblade);
        var blade = player.Slot("Tom", Base.Item.Fireblade);
        Assert.True(data.Charges > 0);
        Assert.Equal((data.Charges, data.EnchantmentCount), (blade.Charges, blade.Enchantment));
    }

    [GameDataFact]
    public void WhoeverIsOnTheScreenGetsItTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Dagger, 2));
        player.Game.Do(new InventoryOpenEvent(Base.PartyMember.Drirr));
        player.Buy(Rejira, Base.Item.Dagger, 1, Yes);
        Assert.Equal(1, Count(player, "Drirr", Base.Item.Dagger));
        Assert.Equal(0, Count(player, "Tom", Base.Item.Dagger));
        Assert.Equal(975, player.Gold("Tom") + player.Gold("Drirr"));
    }

    [GameDataFact]
    public void MerchantsHaveTheirOwnPricesAndTextsTest()
    {
        // Wania: greeting 7, question 8, thanks 9, 80 %
        var wania = new MerchantId(AssetType.Merchant, 100);
        var player = new ServicePlayer();
        player.SetGold(("Tom", 30000));
        var texts = ((EventSetId)Base.EventSet.Wania).ToEventText();
        player.Visit("Merchant 7 8 9 255 80 100", texts);
        string Own(ushort number) => ConversationPlayer.Letters(string.Concat(
            player.Game.Exchange.Resolve<UAlbion.Game.Text.ITextFormatter>().Format(new UAlbion.Formats.Assets.StringId(texts, number)).GetBlocks().Select(x => x.Text)));
        Assert.Equal([Own(7)], player.Messages);

        player.Clear();
        var slot = player.Stock(wania).BackpackSlots.First(x => !x.Item.IsNone);
        int value = player.Data(slot.Item).Value;
        player.Buy(wania, slot.Item, slot.Amount > 1 ? [1, Yes] : [Yes]);
        Assert.Contains(":8", Assert.Single(player.Questions));
        Assert.Equal([Own(9)], player.Messages);
        Assert.Equal(30000 - Math.Max(1, value * 80 / 100), player.Gold("Tom"));
    }

    // ------------------------------------------------------------------ selling

    [GameDataFact]
    public void SellingTest()
    {
        var player = OpenShop(RejiraShop);
        player.SetGold(("Tom", 0));
        player.Give("Tom", Base.Item.IskaiLance); // Worth 750.0
        player.Sell("Tom", Base.Item.IskaiLance, No);
        Assert.Equal(1, Count(player, "Tom", Base.Item.IskaiLance));
        player.Clear();

        player.Sell("Tom", Base.Item.IskaiLance, Yes);
        Assert.Contains("625.0", Assert.Single(player.Questions)); // A sixth less
        Assert.Equal(["Shop_TheItemsHaveBeenSold"], player.Messages);
        Assert.Equal((3125, 3125), (player.Gold("Tom"), player.Gold("Drirr"))); // Everyone gets his share
        Assert.Equal(0, Count(player, "Tom", Base.Item.IskaiLance));
        Assert.Equal(1, player.Stock(Rejira).BackpackSlots[0].Amount);

        // It can be bought again for the full price
        player.SetGold(("Tom", 7500));
        player.Buy(Rejira, Base.Item.IskaiLance, Yes);
        Assert.Equal(3125, player.Gold("Tom") + player.Gold("Drirr"));
    }

    [GameDataFact]
    public void SellingAHeapTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Arrow, 90), (Base.Item.Sword, 1));
        player.Give("Tom", Base.Item.Arrow, 50);
        player.Sell("Tom", Base.Item.Arrow, 20, Yes);
        Assert.Equal([50], player.Offers);
        Assert.Equal(30, player.Slot("Tom", Base.Item.Arrow).Amount);
        Assert.Equal([99, 1, 11, 0], player.Stock(Rejira).BackpackSlots.Take(4).Select(x => (int)x.Amount));

        // Merchants put the same things together even if the player couldn't
        player.Give("Tom", Base.Item.Sword);
        player.Sell("Tom", Base.Item.Sword, Yes);
        Assert.Equal(2, player.Stock(Rejira).BackpackSlots[1].Amount);
    }

    [GameDataFact]
    public void MerchantsRefuseSomeThingsTest()
    {
        var player = OpenShop(RejiraShop);
        TextId WhyNot(ItemId item) => player.Trade.WhyNotSell(player.Slot("Tom", item).Id);

        player.Give("Tom", Base.Item.StrengthAmulet);
        Assert.Equal((TextId)Base.SystemText.InvMsg_ThisIsAVitalItem, WhyNot(Base.Item.StrengthAmulet));

        player.Give("Tom", Base.Item.Sword).Flags = ItemSlotFlags.Broken;
        player.Sell("Tom", Base.Item.Sword);
        Assert.Equal([player.Text(Base.SystemText.Shop_YouCannotSellBrokenThings)], player.Hints);
        Assert.Equal(1, Count(player, "Tom", Base.Item.Sword));
        player.Slot("Tom", Base.Item.Sword).Flags = 0;
        Assert.Equal(TextId.None, WhyNot(Base.Item.Sword));

        var worthless = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Item)
            .Select(x => player.Data(x))
            .First(x => x is { Value: <= 2 } && (x.Flags & ItemFlags.PlotItem) == 0);
        player.Give("Tom", worthless.Id);
        Assert.Equal((TextId)Base.SystemText.Shop_ThisIsAUselessItem, WhyNot(worthless.Id));

        foreach (var slot in player.Stock(Rejira).BackpackSlots)
        {
            slot.Item = Base.Item.Dagger;
            slot.Amount = 99;
        }

        Assert.Equal((TextId)Base.SystemText.Shop_TheMerchantHasNoStorageRoomLeft, WhyNot(Base.Item.Sword));
        player.Stock(Rejira).BackpackSlots[5].Amount = 98;
        player.Give("Tom", Base.Item.Dagger);
        Assert.Equal(TextId.None, WhyNot(Base.Item.Dagger));
    }

    [GameDataFact]
    public void ThingsCanBeSoldOffTheBodyTest()
    {
        var player = OpenShop(RejiraShop);
        player.Wear("Tom", ItemSlotId.Neck, Base.Item.PowerAmulet);
        player.Sell("Tom", Base.Item.PowerAmulet, Yes);
        Assert.Equal(1000 + 4500, player.Gold("Tom") + player.Gold("Drirr"));
        Assert.True(player["Tom"].Inventory.Neck.Item.IsNone);

        player.Wear("Tom", ItemSlotId.Neck, Base.Item.PowerAmulet, ItemSlotFlags.Cursed);
        player.Clear();
        player.Sell("Tom", Base.Item.PowerAmulet, Yes);
        Assert.Equal([player.Text(Base.SystemText.InvMsg_ThisItemIsCursed)], player.Hints);
        Assert.False(player["Tom"].Inventory.Neck.Item.IsNone);
        Assert.Equal(1000 + 4500, player.Gold("Tom") + player.Gold("Drirr"));
    }

    [GameDataFact]
    public void ScrollMerchantsDontBuyTest()
    {
        var player = OpenShop("ScrollMerchant 255 255 255 0 100 101", (Base.Item.LightHealing, 5));
        Assert.True(player.Trade.ActiveMerchant.OnlySells);
        player.Give("Tom", Base.Item.IskaiLance);
        player.Sell("Tom", Base.Item.IskaiLance);
        Assert.Equal(1, Count(player, "Tom", Base.Item.IskaiLance));

        player.Buy(Rejira, Base.Item.LightHealing, 2, Yes);
        Assert.Equal(2, Count(player, "Tom", Base.Item.LightHealing));
    }

    [GameDataFact]
    public void OnlyBuyingIsASuccessTest()
    {
        // The chain goes on when the shop is closed
        var player = OpenShop(RejiraShop, (Base.Item.Dagger, 2));
        player.Game.Observer.Texts.Clear();
        player.Close();
        Assert.Empty(player.Game.Observer.Texts);
        Assert.Null(player.Trade.ActiveMerchant);

        player.Visit(RejiraShop);
        player.Buy(Rejira, Base.Item.Dagger, 1, Yes);
        player.Close();
        Assert.Contains("text 1", Assert.Single(player.Game.Observer.Texts));
    }

    [GameDataFact]
    public void TheShopStaysOpenWhileThereIsAQuestionTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Dagger, 1));
        player.Game.Exchange.Raise(new InventorySellEvent((InventoryId)Rejira, ItemSlotId.Slot0), null);
        player.Close(Yes); // The answer to the first question
        Assert.True(player.IsScreenOpen);
        Assert.Equal(1, Count(player, "Tom", Base.Item.Dagger));
        player.Close();
        Assert.False(player.IsScreenOpen);
    }

    /// <summary>Escape closes the window in front, e.g. the greeting. The shop is still the same afterwards.</summary>
    [GameDataFact]
    public void TheMerchantIsNotForgottenWithTheWindowTest()
    {
        var player = OpenShop("Merchant 255 255 255 0 130 101", (Base.Item.Dagger, 1)); // Worth 2.5
        player.Game.Exchange.Raise(new ShowMessageEvent(Base.SystemText.Shop_TheItemsHaveBeenBought), null);
        var window = player.Game.Windows.OfType<TextDialog>().Single();

        player.Game.Exchange.Raise(new InventoryCloseEvent(), null);
        Assert.DoesNotContain(window, player.Game.Windows);
        Assert.True(player.IsScreenOpen);
        Assert.True(player.Trade.ActiveMerchant is { PricePercent: 130 });

        player.Clear();
        player.Buy(Rejira, Base.Item.Dagger, Yes);
        Assert.Contains("3.2", player.Questions[^1]);
        Assert.Equal(1000 - 32, player.Gold("Tom"));

        player.Close();
        Assert.False(player.IsScreenOpen);
        Assert.Null(player.Trade.ActiveMerchant);
    }

    /// <summary>Afterwards the conversation goes on, and when it's over the keys move the party again</summary>
    [GameDataFact]
    public void TheKeysWorkAfterAConversationWithAMerchantTest()
    {
        foreach (var (map, mode) in new[] { (Base.Map.TorontoBegin, InputMode.World2D), (Base.Map.Beloveno, InputMode.World3D) })
        {
            var player = new ServicePlayer(map);
            var input = new InputManager();
            player.Game.Exchange.Attach(input);
            void Raise(IEvent e) => player.Game.Exchange.Raise(e, null);

            void VisitAnotherScene()
            {
                Raise(new PushSceneEvent(SceneId.Inventory));
                Raise(new PopSceneEvent());
            }

            VisitAnotherScene();
            Assert.Equal(mode, input.InputMode);

            Raise(new StartDialogueEvent(Base.NpcSheet.Christine));
            Assert.Equal(InputMode.Conversation, input.InputMode);
            VisitAnotherScene();
            Assert.Equal(InputMode.Conversation, input.InputMode);
            Assert.Equal(mode, input.InputModeStack.First()); // The next one, when it is over
        }
    }

    /// <summary>The stock belongs to the game that is saved, in the form of the original</summary>
    [GameDataFact]
    public void TheStockIsKeptTest()
    {
        var player = OpenShop(RejiraShop, (Base.Item.Arrow, ItemSlot.Unlimited), (Base.Item.Dagger, 3));
        player.Buy(Rejira, Base.Item.Dagger, 1, Yes);
        player.Close();

        PartyRulesTests.WithSavedGame(player.Game, () =>
        {
            foreach (var slot in player.Stock(Rejira).BackpackSlots)
                slot.Clear();
            player.Game.Do(new LoadGameEvent(PartyRulesTests.SaveSlot));
            Assert.Equal([ItemSlot.Unlimited, 2, 0], player.Stock(Rejira).BackpackSlots.Take(3).Select(x => x.Amount));
            Assert.Equal(1, Count(player, "Tom", Base.Item.Dagger));
        });
    }

    // ------------------------------------------------------------------ leaving

    static AlbionTask Leave(ServicePlayer player, string name, int mode)
    {
        var e = Event.Parse($"remove_party_member PartyMember.{name} {mode} 65535", out _);
        player.Play(e);
        return AlbionTask.CompletedTask;
    }

    [GameDataFact]
    public void WhoLeavesGivesBackHisEquipmentTest()
    {
        var player = new ServicePlayer("Sira");
        player.Wear("Sira", ItemSlotId.Neck, Base.Item.PowerAmulet, ItemSlotFlags.Cursed); // Not even that is a problem
        player.Give("Sira", Base.Item.StrengthAmulet); // Important
        int gold = player.Gold("Sira");
        Assert.True(gold > 0);

        Leave(player, "Sira", 0);
        Assert.Equal(["Tom"], player.Game.Members);
        Assert.True(player.IsScreenOpen);
        Assert.All(player.Sheet("Sira").Inventory.EnumerateBodyParts(), x => Assert.True(x.Item.IsNone));

        void Take(ItemId item)
        {
            var slot = player.Slot("Sira", item).Id;
            player.Game.Do(new InventoryPickupEvent(99, slot.Id, slot.Slot));
            player.Game.Do(new InventoryGiveItemEvent(Base.PartyMember.Tom));
        }

        Take(Base.Item.PowerAmulet);
        Assert.Equal(1, Count(player, "Tom", Base.Item.PowerAmulet));

        player.Clear();
        player.Close();
        Assert.Equal(["Combat_YouveLeftAVitalItem"], player.Messages);
        Assert.True(player.IsScreenOpen);

        Take(Base.Item.StrengthAmulet);
        player.Close(No); // Some things are still there
        Assert.True(player.IsScreenOpen);
        player.Close(Yes);
        Assert.False(player.IsScreenOpen);
        Assert.Equal(gold, player.Gold("Sira")); // What nobody wants he keeps
    }

    [GameDataFact]
    public void NotEveryoneGivesBackHisEquipmentTest()
    {
        foreach (int mode in new[] { 1, 3 })
        {
            var player = new ServicePlayer("Sira");
            Leave(player, "Sira", mode);
            Assert.False(player.IsScreenOpen);
            Assert.False(player["Sira"].Inventory.IsEmpty);
        }

        var poor = new ServicePlayer("Sira");
        foreach (var slot in poor.Sheet("Sira").Inventory.EnumerateAll())
        {
            if (slot.Id.Slot.IsSpecial()) slot.Amount = 0;
            else slot.Clear();
        }

        Leave(poor, "Sira", 2);
        Assert.False(poor.IsScreenOpen);
    }

    [GameDataFact]
    public void NothingGetsLostWithAFullBackpackTest()
    {
        var player = new ServicePlayer("Sira");
        var inventory = player.Sheet("Sira").Inventory;
        foreach (var slot in inventory.BackpackSlots.Where(x => x.Item.IsNone))
            slot.Item = Base.Item.Sword;
        player.Wear("Sira", ItemSlotId.Neck, Base.Item.PowerAmulet);
        int count = inventory.EnumerateAll().Count(x => x.Item.Type == AssetType.Item);

        Leave(player, "Sira", 0);
        Assert.Equal(count, inventory.EnumerateAll().Count(x => x.Item.Type == AssetType.Item));
        player.Game.Do(new InventoryPickupEvent(1, inventory.Id, ItemSlotId.Neck)); // It's still where it was
        player.Game.Do(new InventoryGiveItemEvent(Base.PartyMember.Tom));
        Assert.Equal(1, Count(player, "Tom", Base.Item.PowerAmulet));
    }
}
