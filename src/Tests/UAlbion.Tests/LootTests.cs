using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using Xunit;
using static UAlbion.Base.MonsterSheet;

namespace UAlbion.Tests;

/// <summary>
/// What is left behind after a fight lies in the character screen, in the place of a chest (APRES.C). Everything works there that works with a chest: take, take
/// all, split, swap, put back, throw away, examine, give to somebody else, change the person
/// </summary>
[Collection(GameDataCollection.Name)]
public class LootTests
{
    static readonly InventoryId Tom = new((SheetId)Base.PartySheet.Tom);
    static readonly InventoryId Drirr = new((SheetId)Base.PartySheet.Drirr);

    static TestFight Win(Action<Formats.Assets.Sheets.CharacterSheet> monster, params string[] others)
    {
        var fight = new TestFight(others);
        foreach (var name in others.Append("Tom"))
            fight.Change(name, x => (x.Attributes.Strength.Current, x.Attributes.Strength.Max) = (50, 100));
        fight.Start((Skrinn1, 12));
        fight.Change(12, monster);
        fight.Do(new CombatDamageEvent(12, 1000));
        fight.CloseTexts();
        return fight;
    }

    static IInventoryManager Trade(TestFight fight) => fight.Game.Exchange.Resolve<IInventoryManager>();
    static Inventory Things(TestFight fight, string name) => fight.Sheet(name).Inventory;
    static int Count(TestFight fight, string name, ItemId item) => Things(fight, name).EnumerateAll().Where(x => x.Item == item).Sum(x => x.Amount);
    static void Click(TestFight fight, InventoryId id, ItemSlotId slot) => fight.Do(new InventorySwapEvent(id, slot));
    static void TakeAll(TestFight fight, InventoryId id, ItemSlotId slot) => fight.Do(new InventoryPickupEvent(null, id, slot)); // Double click
    static IEnumerable<LogicalInventorySlot> Places(TestFight fight) => fight.Descendants.OfType<InventoryLeftBehindPane>().SelectMany(ConversationPlayer.Descendants).OfType<LogicalInventorySlot>();

    [GameDataFact]
    public void ItIsTheCharacterScreen()
    {
        var fight = Win(x =>
        {
            x.Inventory.RightHand.Set(Base.Item.Sword, 1);
            x.Inventory.Slots[3].Set(Base.Item.Torch, 7);
            x.Inventory.Slots[4].Set(Base.Item.BeastmastersKey, 1);
            x.Inventory.Gold.Set(AssetId.Gold, 50);
            x.Inventory.Rations.Set(AssetId.Rations, 3);
        }, "Drirr");
        Assert.Equal(SceneId.Inventory, fight.Game.Scene);
        Assert.Equal([Base.Item.BeastmastersKey, Base.Item.Sword, Base.Item.Torch], fight.Loot.Take(3).Select(x => x.Item)); // Vital things first, nobody has to look for them. Then what he wore
        Assert.Equal(24 + 2, Places(fight).Count()); // At least four rows
        Assert.All(Places(fight), x => Assert.True(x.IsLeftBehind));

        // Split, into the hand of Tom
        var torches = Inventory.LootSlot(Enumerable.Range(0, 24).Single(i => fight.Game.State.GetInventory(InventoryId.CombatLoot).Slots[i].Item == Base.Item.Torch));
        Click(fight, InventoryId.CombatLoot, torches);
        var question = Assert.Single(fight.Game.Windows.OfType<NumericPromptDialog>());
        question.Remove();
        fight.Do(new InventoryPickupEvent(4, InventoryId.CombatLoot, torches));
        Assert.Equal(Base.Item.Torch, Trade(fight).ItemInHand.Item);
        Assert.Equal(4, Trade(fight).ItemInHand.Amount);
        Click(fight, Tom, (ItemSlotId)2);
        Assert.Equal(4, Count(fight, "Tom", Base.Item.Torch));

        // Another person takes the rest, and gets it on his portrait
        fight.Do(new InventoryOpenEvent(Base.PartyMember.Drirr));
        Assert.True(fight.IsLootShown); // Still the same place
        TakeAll(fight, InventoryId.CombatLoot, torches);
        fight.Do(new InventoryGiveItemEvent(Base.PartyMember.Drirr));
        Assert.Equal(3, Count(fight, "Drirr", Base.Item.Torch));

        // It can be put back, also to another place
        Click(fight, Drirr, Things(fight, "Drirr").Slots.First(x => x.Item == Base.Item.Torch).Id.Slot);
        fight.Game.Windows.OfType<NumericPromptDialog>().SingleOrDefault()?.Remove();
        TakeAll(fight, Drirr, Things(fight, "Drirr").Slots.First(x => x.Item == Base.Item.Torch).Id.Slot);
        Click(fight, InventoryId.CombatLoot, (ItemSlotId)20);
        Assert.Equal(3, fight.Game.State.GetInventory(InventoryId.CombatLoot).Slots[20].Amount);

        // Money and food, and what is too heavy or not wanted stays
        TakeAll(fight, InventoryId.CombatLoot, ItemSlotId.Gold);
        Click(fight, Drirr, ItemSlotId.Gold);
        Assert.Equal(50, Things(fight, "Drirr").Gold.Amount);
        fight.Do(new TakeAllEvent()); // The key for it
        Assert.True(fight.IsOver); // Nothing is left, so the screen closes
        Assert.Equal(1, Count(fight, "Tom", Base.Item.BeastmastersKey) + Count(fight, "Drirr", Base.Item.BeastmastersKey));
        Assert.Equal(3, Things(fight, "Tom").Rations.Amount + Things(fight, "Drirr").Rations.Amount);
        Assert.Equal(1, Count(fight, "Tom", Base.Item.Sword) + Count(fight, "Drirr", Base.Item.Sword));
        Assert.Equal(SceneId.World2D, fight.Game.Scene);
        Assert.Empty(fight.Game.Observer.Errors);
    }

    /// <summary>Whoever wants something can put it on at once. The rules are those of the character screen: nothing broken, a knife of the Iskai into the hand, a second ring on the other finger</summary>
    [GameDataFact]
    public void PutOnAtOnce()
    {
        var fight = Win(x =>
        {
            x.Inventory.Slots[0].Set(Base.Item.Sword, 1, ItemSlotFlags.Broken);
            x.Inventory.Slots[1].Set(Base.Item.IskaiKnife, 1);
            x.Inventory.Slots[2].Set(Base.Item.IceRing, 1);
            x.Inventory.Slots[3].Set(Base.Item.FireRing, 1);
            x.Inventory.Slots[4].Set(Base.Item.Torch, 1);
        });
        var tom = Things(fight, "Tom");
        ItemSlotId Of(Base.Item x) => fight.Loot.Single(y => y.Item == (ItemId)x).Id.Slot;
        void PutOn(Base.Item x)
        {
            TakeAll(fight, InventoryId.CombatLoot, Of(x));
            Click(fight, Tom, ItemSlotId.CharacterBody);
        }

        var place = Of(Base.Item.Sword);
        PutOn(Base.Item.Sword);
        Assert.Equal(Base.Item.Sword, Trade(fight).ItemInHand.Item); // It's broken
        Assert.True(tom.RightHand.Item.IsNone);
        Assert.True(Trade(fight).PutItemInHandBack()); // The right button
        Assert.Equal((place, ItemSlotFlags.Broken), (Of(Base.Item.Sword), fight.Loot.Single(x => x.Item == Base.Item.Sword).Flags));

        PutOn(Base.Item.IskaiKnife);
        PutOn(Base.Item.IceRing);
        PutOn(Base.Item.FireRing);
        Assert.True(Trade(fight).ItemInHand.Item.IsNone);
        Assert.Equal(((ItemId)Base.Item.IskaiKnife, (ItemId)Base.Item.IceRing, (ItemId)Base.Item.FireRing), (tom.RightHand.Item, tom.RightFinger.Item, tom.LeftFinger.Item));
        Assert.True(tom.GetSlot(ItemSlotId.Tail).Item.IsNone);

        // What he wears goes into the loot, and changes places with something of it
        fight.Do(new InventoryPickupEvent(null, Tom, ItemSlotId.RightHand));
        Click(fight, InventoryId.CombatLoot, Of(Base.Item.Torch));
        Assert.Equal(Base.Item.Torch, Trade(fight).ItemInHand.Item);
        Click(fight, Tom, tom.BackpackSlots.First(x => x.Item.IsNone).Id.Slot);
        Assert.Equal([Base.Item.IskaiKnife, Base.Item.Sword], fight.Loot.Select(x => x.Item).OrderBy(x => x == Base.Item.Sword));

        fight.Do(new InventoryCloseEvent());
        fight.Do(new RespondEvent(1));
        Assert.True(fight.IsOver);
        Assert.Equal((0, 0, 1), (Count(fight, "Tom", Base.Item.Sword), Count(fight, "Tom", Base.Item.IskaiKnife), Count(fight, "Tom", Base.Item.Torch)));
        Assert.Empty(fight.Game.Observer.Errors);
    }

    /// <summary>A fight in the middle of the story: the chain goes on when the party has left the things, not before, and nobody can save so long</summary>
    [GameDataTheory]
    [InlineData(Base.Map.TorontoBegin, SceneId.World2D)]
    [InlineData(Base.Map.Jirinaar, SceneId.World3D)]
    public void TheStoryWaits(Base.Map map, SceneId scene)
    {
        var fight = new TestFight { Afterwards = new SwitchEvent(SwitchOperation.Set, Base.Switch.Switch123, 0) };
        fight.Game.Do($"load_map Map.{map}");
        Assert.Equal(scene, fight.Game.Scene);
        fight.Start((Skrinn1, 12));
        fight.Change(12, x => x.Inventory.Slots[3].Set(Base.Item.Torch, 6));
        fight.Do(new CombatDamageEvent(12, 1000));
        fight.CloseTexts();
        Assert.True(fight.IsLootShown);
        Assert.False(fight.Game.State.GetSwitch(Base.Switch.Switch123));
        Assert.False(((GameState)fight.Game.State).CanSave);
        fight.Do(new InventoryCloseEvent());
        Assert.False(fight.IsOver); // Really?
        fight.Do(new RespondEvent(1));
        Assert.True(fight.IsOver);
        Assert.True(fight.Game.State.GetSwitch(Base.Switch.Switch123));
        Assert.Equal(scene, fight.Game.Scene);
        Assert.True(((GameState)fight.Game.State).CanSave);
        Assert.Null(fight.Game.State.GetInventory(InventoryId.CombatLoot)); // Left there for good
        Assert.Empty(fight.Game.Observer.Errors);
    }

    [GameDataFact]
    public void OnlyWhatIsThereHasAPlace()
    {
        var fight = Win(x => x.Inventory.Gold.Set(AssetId.Gold, 12));
        Assert.Equal([ItemSlotId.Gold], Places(fight).Select(SlotOf)); // Neither food nor any rows
        TakeAll(fight, InventoryId.CombatLoot, ItemSlotId.Gold);
        Assert.False(fight.IsOver); // It is in the hand and could still go back
        Click(fight, Tom, ItemSlotId.Gold);
        Assert.True(fight.IsOver);

        fight = Win(_ => { }); // Nothing at all: no screen
        Assert.True(fight.IsOver);
        Assert.Equal(SceneId.World2D, fight.Game.Scene);
    }

    static ItemSlotId SlotOf(LogicalInventorySlot x) => Enum.GetValues<ItemSlotId>().First(id => x.ToString().EndsWith($"{id}", StringComparison.Ordinal));

    /// <summary>What can't be carried stays, and "take all" doesn't make anybody so heavy that he can't walk any more</summary>
    [GameDataFact]
    public void TakeAllKnowsTheWeight()
    {
        var fight = new TestFight();
        fight.Change("Tom", x => (x.Attributes.Strength.Current, x.Attributes.Strength.Max) = (5, 100));
        fight.Item(Base.Item.Sword, x => x.Weight = 1000);
        fight.Start((Skrinn1, 12));
        fight.Change(12, x => { for (int i = 0; i < 20; i++) x.Inventory.Slots[i].Set(Base.Item.Sword, 1); });
        fight.Do(new CombatDamageEvent(12, 1000));
        fight.CloseTexts();
        fight.Do(new TakeAllEvent());
        var tom = fight.Game.Party.Leader.Effective;
        int taken = Count(fight, "Tom", Base.Item.Sword);
        Assert.InRange(taken, 1, 19);
        Assert.Equal(20 - taken, fight.Loot.Count);
        Assert.True(tom.TotalWeight < tom.MaxWeight);

        // One more by hand is his own decision
        TakeAll(fight, InventoryId.CombatLoot, fight.Loot[0].Id.Slot);
        Click(fight, Tom, Things(fight, "Tom").BackpackSlots.First(x => x.Item.IsNone).Id.Slot);
        Assert.Equal(taken + 1, Count(fight, "Tom", Base.Item.Sword));
    }

    [GameDataFact]
    public void AVitalThingAndNoRoomForIt()
    {
        var fight = new TestFight();
        fight.Change("Tom", x =>
        {
            for (int i = 0; i < 24; i++)
                x.Inventory.Slots[i].Set(Base.Item.Sword, 1);
        });
        fight.Start((Skrinn1, 12));
        fight.Change(12, x =>
        {
            x.Inventory.Slots[3].Set(Base.Item.Dagger, 1);
            x.Inventory.Slots[4].Set(Base.Item.BeastmastersKey, 1);
        });
        fight.Do(new CombatDamageEvent(12, 1000));
        fight.CloseTexts();

        // It can neither be left
        fight.Do(new InventoryCloseEvent());
        fight.CloseTexts(); // It is vital
        Assert.Equal(2, fight.Loot.Count);
        fight.Do(new InventoryDiscardEvent(0, 0, InventoryId.CombatLoot, ItemSlotId.Slot0)); // Nor thrown away
        Assert.Empty(fight.Game.Windows.OfType<YesNoMessageBox>());

        // But a sword can be, and then the fight can be left with the key
        fight.Do(new InventoryPickupEvent(1, Tom, ItemSlotId.Slot0));
        fight.Do(new InventoryDestroyItemInHandEvent());
        TakeAll(fight, InventoryId.CombatLoot, ItemSlotId.Slot0);
        Click(fight, Tom, ItemSlotId.Slot0);
        fight.Do(new InventoryCloseEvent());
        fight.Do(new RespondEvent(2));
        Assert.False(fight.IsOver); // Not yet
        fight.Do(new InventoryCloseEvent());
        fight.Do(new RespondEvent(1)); // The dagger can stay
        Assert.True(fight.IsOver);
        Assert.Equal(1, Count(fight, "Tom", Base.Item.BeastmastersKey));
        Assert.Equal(0, Count(fight, "Tom", Base.Item.Dagger));
        Assert.Equal(SceneId.World2D, fight.Game.Scene);
    }

    [GameDataFact]
    public void ThrownAwayThingsAreGone()
    {
        var fight = Win(x => x.Inventory.Slots[3].Set(Base.Item.Torch, 1));
        fight.Do(new InventoryDiscardEvent(0, 0, InventoryId.CombatLoot, ItemSlotId.Slot0));
        fight.Do(new RespondEvent(1)); // Really
        Assert.True(fight.IsOver); // It was the last one
        Assert.Equal(0, Count(fight, "Tom", Base.Item.Torch));
    }

    /// <summary>Closed with something in the hand: it goes back to where it was, into the loot as well. Another game takes away both</summary>
    [GameDataFact]
    public void NothingStaysInTheHand()
    {
        var fight = Win(x => x.Inventory.Slots[3].Set(Base.Item.Torch, 6));
        fight.Change("Tom", x => x.Inventory.Slots[0].Set(Base.Item.Sword, 1));
        fight.Do(new InventoryPickupEvent(1, Tom, ItemSlotId.Slot0));
        fight.Do(new InventoryCloseEvent());
        Assert.Equal(Base.Item.Sword, Things(fight, "Tom").Slots[0].Item);
        Assert.True(Trade(fight).ItemInHand.Item.IsNone);
        fight.Do(new RespondEvent(2));
        fight.Do(new InventoryPickupEvent(4, InventoryId.CombatLoot, ItemSlotId.Slot0));
        Assert.Equal(2, fight.Loot.Single().Amount);
        fight.Do(new InventoryCloseEvent());
        fight.Do(new RespondEvent(2));
        Assert.Equal(6, fight.Loot.Single().Amount);

        fight.Do(new InventoryPickupEvent(4, InventoryId.CombatLoot, ItemSlotId.Slot0));
        fight.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
        Assert.True(Trade(fight).ItemInHand.Item.IsNone);
        Assert.Null(fight.Game.State.GetInventory(InventoryId.CombatLoot));
        Assert.Equal(SceneId.World2D, fight.Game.Scene);
        Assert.Equal(0, Count(fight, "Tom", Base.Item.Torch));
    }

    /// <summary>The largest group of the game leaves 46 different piles. The original loses everything behind the 42nd, here one can scroll</summary>
    [GameDataTheory]
    [InlineData(1, 4, false)]
    [InlineData(24, 4, false)]
    [InlineData(25, 5, false)] // The original has four rows for these, and one thing too many
    [InlineData(42, 7, false)]
    [InlineData(46, 7, true)]
    public void EverythingCanBeReached(int count, int rows, bool scrolls)
    {
        var things = Enum.GetValues<Base.Item>().Select(x => new HeadlessItem(x)).ToList();
        var fight = new TestFight();
        fight.Start((Skrinn1, 12), (Skrinn1, 0));
        var items = things.Select(x => fight.Game.Assets.LoadItem(x.Id)).Where(x => x != null && !x.IsStackable).Select(x => x.Id).Distinct().Take(count).ToList();
        Assert.Equal(count, items.Count);
        foreach (var (tile, first) in new[] { (0, 0), (12, 23) })
            fight.Change(tile, x =>
            {
                for (int i = 0; i < 23 && first + i < count; i++)
                    x.Inventory.Slots[i].Set(items[first + i], 1);
            });
        fight.Do(new CombatDamageEvent(-1, 1000));
        fight.CloseTexts();
        Assert.Equal(count, fight.Loot.Count);
        Assert.Equal(rows * 6, Places(fight).Count());

        var seen = new HashSet<string>(Places(fight).Select(x => x.ToString()));
        Assert.Equal(!scrolls, fight.Loot.All(x => seen.Contains($"InventorySlot:{x.Id}")));
        fight.Do(new UiScrollEvent(-1)); // Down
        seen.UnionWith(Places(fight).Select(x => x.ToString()));
        Assert.All(fight.Loot, x => Assert.Contains($"InventorySlot:{x.Id}", seen));
        fight.Do(new UiScrollEvent(-1));
        fight.Do(new UiScrollEvent(1));
        fight.Do(new UiScrollEvent(1));
        Assert.Equal(rows * 6, Places(fight).Count());

        // Each of them can be taken
        var last = fight.Loot[^1];
        var item = last.Item;
        TakeAll(fight, InventoryId.CombatLoot, last.Id.Slot);
        Assert.Equal(item, Trade(fight).ItemInHand.Item);
        Click(fight, InventoryId.CombatLoot, last.Id.Slot); // And put back
        Assert.Equal(count, fight.Loot.Count);
    }

    readonly record struct HeadlessItem(ItemId Id)
    {
        public HeadlessItem(Base.Item x) : this((ItemId)x) { }
    }

    /// <summary>The leader is unconscious at the end: the question comes first, and the new one stands in front of the things</summary>
    [GameDataFact]
    public void TheNewLeaderComesFirst()
    {
        var fight = new TestFight("Drirr", "Sira");
        fight.Start((Skrinn1, 12));
        fight.Change(12, x => x.Inventory.Slots[3].Set(Base.Item.Torch, 1));
        fight.Set(Formats.Assets.Sheets.PlayerCondition.Unconscious, "Tom");
        fight.Do(new CombatDamageEvent(12, 1000));
        Assert.True(fight.Game.IsAskingForLeader);
        Assert.Equal((SceneId.Combat, false), (fight.Game.Scene, fight.IsLootShown));
        fight.Do(new RespondEvent(2));
        fight.CloseTexts();
        Assert.False(fight.Game.IsAskingForLeader);
        Assert.NotEqual((PartyMemberId)Base.PartyMember.Tom, fight.Game.Party.Leader.Id);
        Assert.True(fight.IsLootShown);
        Assert.Contains(fight.Descendants.OfType<LogicalInventorySlot>(), x => x.ToString().Contains(fight.Game.Party.Leader.Id.ToString().Split('.')[1], StringComparison.Ordinal)); // His things beside it
    }
}
