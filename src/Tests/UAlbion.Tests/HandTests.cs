using System;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Gui.Status;
using Xunit;

namespace UAlbion.Tests;

/// <summary>What somebody holds in the hand always belongs to someone, whatever happens to the screen or the game</summary>
[Collection(GameDataCollection.Name)]
public class HandTests
{
    static ServicePlayer OpenInventory(params string[] members)
    {
        var player = new ServicePlayer(members);
        foreach (var name in members.Append("Tom"))
            Empty(player, name);
        player.Game.Do(new InventoryOpenEvent(Base.PartyMember.Tom));
        return player;
    }

    static void Empty(ServicePlayer player, string name)
    {
        foreach (var slot in player.Sheet(name).Inventory.EnumerateAll())
        {
            if (slot.Id.Slot.IsSpecial()) slot.Amount = 0;
            else slot.Clear();
        }
    }

    static ItemSlot Slot(ServicePlayer player, string name, int index) => player.Sheet(name).Inventory.Slots[index]; // In the backpack
    static void PickUp(ServicePlayer player, ItemSlot slot, int amount = 1) => player.Game.Do(new InventoryPickupEvent((ushort)amount, slot.Id.Id, slot.Id.Slot));
    static void Click(ServicePlayer player, ItemSlot slot) => player.Game.Do(new InventorySwapEvent(slot.Id.Id, slot.Id.Slot));

    static void AssertHandIsEmpty(ServicePlayer player)
    {
        Assert.True(player.Trade.ItemInHand.Item.IsNone);
        Assert.Equal(0, player.Trade.ItemInHand.Amount);
    }

    static void Close(ServicePlayer player)
    {
        Assert.False(player.Trade.ItemInHand.Item.IsNone);
        player.Close();
        Assert.False(player.IsScreenOpen);
        AssertHandIsEmpty(player);
    }

    /// <summary>With the right button, wherever it is clicked. The menus are for an empty hand</summary>
    [GameDataTheory]
    [InlineData("slot", 1)]
    [InlineData("portrait", 1)]
    [InlineData("screen", 0)]
    public void TheRightButtonPutsItBackTest(string where, int expectedMenus)
    {
        var player = OpenInventory();
        var torches = Slot(player, "Tom", 7).Set(Base.Item.Torch, 8);
        Slot(player, "Tom", 5).Set(Base.Item.Sword, 1);
        int menus = 0;
        player.Game.Exchange.Attach(new AdHocComponent("menus", x => x.On<ContextMenuEvent>(_ => menus++)));
        var portrait = new StatusBarPortrait(0);
        player.Game.Exchange.Attach(portrait);
        var all = ConversationPlayer.Descendants((Component)player.Game.Exchange.Resolve<Game.State.ISceneManager>().ActiveScene).ToList();
        IComponent target = where switch
        {
            "slot" => ConversationPlayer.Descendants(all.OfType<LogicalInventorySlot>().Single(x => x.ToString().EndsWith("Tom:5", StringComparison.Ordinal))).OfType<Button>().Single(),
            "portrait" => portrait,
            _ => all.OfType<InventoryScreen>().Single()
        };

        void RightClick()
        {
            foreach (var e in new IEvent[] { new HoverEvent(), new UiRightClickEvent(), new UiRightReleaseEvent() })
                target.Receive(e, null);
        }

        PickUp(player, torches, 5);
        RightClick();
        Assert.Equal((8, 0), (torches.Amount, menus));
        AssertHandIsEmpty(player);
        RightClick();
        Assert.Equal(expectedMenus, menus);
    }

    [GameDataFact]
    public void ItGoesBackToItsPlaceTest()
    {
        var player = OpenInventory();
        var sword = Slot(player, "Tom", 5).Set(Base.Item.Sword, 1, ItemSlotFlags.ExtraInfo);
        var torches = Slot(player, "Tom", 7).Set(Base.Item.Torch, 8);
        player.Sheet("Tom").Inventory.Gold.Set(AssetId.Gold, 100);

        PickUp(player, sword);
        Close(player);
        Assert.Equal(Base.Item.Sword, sword.Item);
        Assert.Equal(ItemSlotFlags.ExtraInfo, sword.Flags);

        player.Game.Do(new InventoryOpenEvent(Base.PartyMember.Tom));
        PickUp(player, torches, 5);
        Close(player);
        Assert.Equal(8, torches.Amount);

        player.Game.Do(new InventoryOpenEvent(Base.PartyMember.Tom));
        player.Game.Do(new InventoryPickupEvent(60, player.Sheet("Tom").Inventory.Id, ItemSlotId.Gold));
        Assert.Equal(40, player.Gold("Tom"));
        Close(player);
        Assert.Equal(100, player.Gold("Tom"));
        Assert.Equal(2, player.Sheet("Tom").Inventory.BackpackSlots.Count(x => !x.Item.IsNone));
    }

    [GameDataFact]
    public void ItFindsAnotherPlaceTest()
    {
        var player = OpenInventory("Drirr");
        var first = Slot(player, "Tom", 0).Set(Base.Item.Sword, 1);
        var second = Slot(player, "Tom", 1).Set(Base.Item.Dagger, 1);
        PickUp(player, first);
        Click(player, second); // Now the dagger is in the hand, and the sword in its place
        Close(player);
        Assert.Equal(Base.Item.Dagger, first.Item);
        Assert.Equal(Base.Item.Sword, second.Item);

        // The chest is full by now, so somebody has to take it
        var chest = (Inventory)player.Game.State.GetInventory(new InventoryId((ChestId)Base.Chest.Unknown1_Empty));
        foreach (var slot in chest.BackpackSlots)
            slot.Set(Base.Item.Sword, 1);
        foreach (var slot in player.Sheet("Tom").Inventory.BackpackSlots.Where(x => x.Item.IsNone))
            slot.Set(Base.Item.Sword, 1);

        var strong = Slot(player, "Drirr", 3).Set(Base.Item.StrengthAmulet, 1);
        player.Game.Do(new InventoryOpenEvent(Base.PartyMember.Tom));
        PickUp(player, strong);
        Click(player, chest.Slots[4]);
        Close(player);
        Assert.Equal(Base.Item.StrengthAmulet, chest.Slots[4].Item);
        Assert.Equal(Base.Item.Sword, Slot(player, "Drirr", 0).Item);
    }

    /// <summary>The ring of the original does something when it is put on, so it has to know</summary>
    [GameDataFact]
    public void WhatIsWornIsPutOnAgainTest()
    {
        var player = OpenInventory();
        var ring = player.Wear("Tom", player.Data(Base.Item.WhiteRing).SlotType, Base.Item.WhiteRing);
        PickUp(player, ring);
        Assert.True(ring.Item.IsNone);

        bool wasAsked = false;
        player.Game.Exchange.Attach(new ChainListener(e => wasAsked |= e.Action?.Type == ActionType.EquipItem));
        player.Close();
        Assert.True(player.IsScreenOpen); // Tom says something about it
        player.Game.Exchange.Raise(new DismissMessageEvent(), null);
        Assert.False(player.IsScreenOpen);
        AssertHandIsEmpty(player);
        Assert.Equal(Base.Item.WhiteRing, ring.Item);
        Assert.True(wasAsked);
    }

    /// <summary>If the text stayed behind in the closed screen, its script would never end, and nobody could save again</summary>
    [GameDataFact]
    public void TextsOfScriptsAreClosedFirstTest()
    {
        var player = OpenInventory();
        var ring = Slot(player, "Tom", 5).Set(Base.Item.WhiteRing, 1);
        PickUp(player, ring);
        player.Play(new InventorySwapEvent(ring.Id.Id, player.Data(Base.Item.WhiteRing).SlotType)); // Tom says something about it
        Assert.False(player.Game.State.CanSave);

        player.Game.Exchange.Raise(new InventoryCloseEvent(), null);
        Assert.True(player.IsScreenOpen);
        Assert.True(player.Game.State.CanSave);
        player.Game.Exchange.Raise(new InventoryCloseEvent(), null);
        Assert.False(player.IsScreenOpen);
    }

    /// <summary>These close by themselves, whatever the player has in his hand</summary>
    [GameDataFact]
    public void OpenedLocksDontKeepItTest()
    {
        foreach (bool isTrap in new[] { false, true })
        {
            var player = OpenInventory();
            player.Close();
            player.Sheet("Tom").Attributes.Dexterity.Current = 0; // He can't jump aside
            var door = (IBranchingEvent)Event.Parse("door Door.HClan_HunterClanKey Item.HunterClanKey 50 255 255", out _);
            var trap = new EventNode(1, new TextEvent(1, TextLocation.NoPortrait, SheetId.None));
            var set = new TestEventSet(player.Game.Maps.Current.MapId.ToMapText(), new BranchNode(0, door) { NextIfFalse = trap }, trap);
            player.Play(new TriggerChainEvent(set, 0, new EventSource(player.Game.Maps.Current.MapId, TriggerType.Normal)));
            Assert.True(player.IsScreenOpen);

            var sword = Slot(player, "Tom", 5).Set(Base.Item.Sword, 1);
            PickUp(player, sword);
            player.Play(isTrap ? new LockPickFailedEvent() : new LockOpenedEvent());
            Assert.False(player.IsScreenOpen);
            AssertHandIsEmpty(player);
            Assert.Equal(Base.Item.Sword, sword.Item);
            Assert.Equal(isTrap ? 1 : 0, player.Game.Observer.Texts.Count(x => x.StartsWith("text 1", StringComparison.Ordinal)));
        }
    }

    /// <summary>Nobody gets experience a second time for putting something into a chest</summary>
    [GameDataFact]
    public void ChestsDontNoticeTest()
    {
        var player = OpenInventory();
        player.Game.Do(new LoadMapEvent(Base.Map.TorontoPart1));
        var chest = (Inventory)player.Game.State.GetInventory(new InventoryId((ChestId)Base.Chest.Unknown1_Empty));
        var pistol = chest.Slots[0].Set(Base.Item.Pistol, 1);
        int experience = player.Sheet("Tom").Combat.ExperiencePoints;

        player.Game.Do(new InventoryOpenEvent(Base.PartyMember.Tom));
        PickUp(player, pistol);
        Close(player);
        Assert.Equal(Base.Item.Pistol, pistol.Item);
        Assert.Equal(experience, player.Sheet("Tom").Combat.ExperiencePoints);
    }

    /// <summary>A window in front is closed first. That is no reason to put anything back.</summary>
    [GameDataFact]
    public void WindowsAreClosedFirstTest()
    {
        var player = OpenInventory();
        PickUp(player, Slot(player, "Tom", 5).Set(Base.Item.Sword, 1));
        player.Game.Exchange.Raise(new ShowMessageEvent(Base.SystemText.InvMsg_ThisIsAVitalItem), null);
        player.Game.Exchange.Raise(new InventoryCloseEvent(), null);
        Assert.True(player.IsScreenOpen);
        Assert.Equal(Base.Item.Sword, player.Trade.ItemInHand.Item);
        Close(player);
    }

    [GameDataFact]
    public void VitalThingsAreNotForgottenInTheHandTest()
    {
        var player = new ServicePlayer("Sira");
        Empty(player, "Sira");
        player.Give("Sira", Base.Item.StrengthAmulet); // Important
        player.Play(Event.Parse("remove_party_member PartyMember.Sira 0 65535", out _));

        PickUp(player, player.Slot("Sira", Base.Item.StrengthAmulet));
        player.Clear();
        player.Close();
        Assert.Equal(["Combat_YouveLeftAVitalItem"], player.Messages);
        Assert.True(player.IsScreenOpen);
        AssertHandIsEmpty(player);

        PickUp(player, player.Slot("Sira", Base.Item.StrengthAmulet));
        player.Game.Do(new InventoryGiveItemEvent(Base.PartyMember.Tom));
        player.Close();
        Assert.False(player.IsScreenOpen);
        Assert.Equal(1, player.Trade.GetItemCount(player.Sheet("Tom").Inventory.Id, Base.Item.StrengthAmulet));
    }

    [GameDataFact]
    public void ItIsSavedTest()
    {
        var player = OpenInventory();
        PickUp(player, Slot(player, "Tom", 5).Set(Base.Item.StrengthAmulet, 1));
        PartyRulesTests.WithSavedGame(player.Game, () => // There is a key for that, it works everywhere
        {
            AssertHandIsEmpty(player);
            player.Game.Do(new LoadGameEvent(PartyRulesTests.SaveSlot));
            Assert.Equal(Base.Item.StrengthAmulet, Slot(player, "Tom", 5).Item);
        });
    }

    [GameDataFact]
    public void ItBelongsToThePreviousGameTest()
    {
        var player = OpenInventory("Drirr");
        player.SetGold(("Tom", 1000), ("Drirr", 0));
        PartyRulesTests.WithSavedGame(player.Game, () =>
        {
            foreach (IEvent begin in new IEvent[] { new LoadGameEvent(PartyRulesTests.SaveSlot), new NewGameEvent(Base.Map.TorontoBegin, 31, 76) })
            {
                player.Game.Do(new InventoryOpenEvent(Base.PartyMember.Tom));
                player.Game.Do(new InventoryPickupEvent(500, player.Sheet("Tom").Inventory.Id, ItemSlotId.Gold));
                Assert.Equal(500, player.Trade.ItemInHand.Amount);

                player.Game.Do(begin);
                AssertHandIsEmpty(player);
                int gold = player.Gold("Tom");
                player.Game.Do(new InventoryGiveItemEvent(Base.PartyMember.Tom));
                Assert.Equal(gold, player.Gold("Tom"));
                player.Game.Do(new LoadGameEvent(PartyRulesTests.SaveSlot));
            }
        });
    }
}

class ChainListener : Component
{
    public ChainListener(Action<TriggerChainEvent> onChain) => On(onChain);
}
