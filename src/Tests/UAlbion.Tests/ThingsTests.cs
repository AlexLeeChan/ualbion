using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Events.Transitions;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Input;
using UAlbion.Game.Magic;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Things: what is known about them, what changes when they are used, and that a saved game knows all of them</summary>
[Collection(GameDataCollection.Name)]
public class ThingsTests
{
    const ushort SaveSlot = 787; // Not used by any other test
    readonly HeadlessGame _game = new(true);
    Inventory Tom => ((CharacterSheet)_game.State.GetSheet(Base.PartySheet.Tom)).Inventory;
    static InventoryId TomId => new((PartyMemberId)Base.PartyMember.Tom);
    void Raise(IEvent e) => _game.Exchange.Raise(e, null);
    string Text(TextId id, params object[] args) => string.Concat(_game.Exchange.Resolve<ITextFormatter>().Format(id, args).GetBlocks().Select(x => x.Text));
    IInventoryManager Trade => _game.Exchange.Resolve<IInventoryManager>();

    void GoTo(Base.Map map, int x, int y)
    {
        Raise(new NewGameEvent(map, (ushort)x, (ushort)y));
        _game.Run(1);
        foreach (var slot in Tom.EnumerateAll().Where(s => !s.Id.Slot.IsSpecial()))
            slot.Clear();
        _game.Observer.Texts.Clear();
        Changed();
    }

    void Changed() => Raise(new InventoryChangedEvent(TomId));
    int Count(ItemId item) => Tom.EnumerateAll().Where(x => x.Item == item).Sum(x => x.Amount);

    /// <summary>
    /// What broke in a fight lies with the loot. It could be put on again and was worth nothing: Tom hit with his bare hands for
    /// days. Without a weapon nobody could wear a shield, and an Iskai had no more hands than a man (Do_put_item_in_char)
    /// </summary>
    [GameDataTheory]
    [InlineData("Tom", "Sword", "RightHand", true)]
    [InlineData("Tom", "Sword", "RightHand", false, "broken")]
    [InlineData("Tom", "LightChainmail", "Chest", false, "broken")]
    [InlineData("Tom", "IskaiSword", "RightHand", false, "class")]
    [InlineData("Tom", "Torch", "RightHand", false, "nothing to wear")]
    [InlineData("Tom", "RoundShield", "LeftHand", true)]
    [InlineData("Tom", "RoundShield", "LeftHand", true, null, "RightHand", "Sword")]
    [InlineData("Tom", "RoundShield", "LeftHand", true, null, "LeftHand", "BigShield")]
    [InlineData("Tom", "RoundShield", "LeftHand", false, "hands", "RightHand", "TwoHander")]
    [InlineData("Tom", "TwoHander", "RightHand", false, "hands", "LeftHand", "RoundShield")]
    [InlineData("Tom", "TwoHander", "RightHand", true, null, "RightHand", "Sword")]
    [InlineData("Drirr", "IskaiLance", "RightHand", true, null, "LeftHand", "IskaiShield")]
    [InlineData("Drirr", "IskaiShield", "LeftHand", true, null, "RightHand", "IskaiSword", "Tail", "BigIskaiDagger")]
    [InlineData("Drirr", "IskaiShield", "LeftHand", false, "hands", "RightHand", "IskaiLance", "Tail", "BigIskaiDagger")]
    [InlineData("Drirr", "IskaiKnife", "Tail", true)] // Whoever clicks on a free place means it
    [InlineData("Tom", "IskaiKnife", "RightHand", true)]
    [InlineData("Drirr", "IskaiKnife", "Tail", false, "hands", "RightHand", "IskaiLance", "LeftHand", "IskaiShield")]
    public void WhoCanWearWhatTest(string who, string thing, string place, bool isWorn, string reason = null, params string[] worn)
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        var id = new InventoryId((PartyMemberId)Enum.Parse<Base.PartyMember>(who));
        var inventory = ((CharacterSheet)_game.State.GetSheet(id.ToSheetId())).Inventory;
        foreach (var slot in inventory.EnumerateAll().Where(s => !s.Id.Slot.IsSpecial()))
            slot.Clear();
        for (int i = 0; i < worn.Length; i += 2)
            inventory.GetSlot(Enum.Parse<ItemSlotId>(worn[i])).Set(Enum.Parse<Base.Item>(worn[i + 1]), 1);

        IText shown = null;
        _game.Exchange.Attach(new HoverListener(x => shown = x ?? shown));
        ItemId item = Enum.Parse<Base.Item>(thing);
        inventory.Slots[0].Set(item, 1, reason == "broken" ? ItemSlotFlags.Broken : 0);
        Raise(new InventoryChangedEvent(id));
        Raise(new InventorySwapEvent(id, ItemSlotId.Slot0));
        Assert.Equal(item, Trade.ItemInHand.Item);
        shown = null;
        Raise(new InventorySwapEvent(id, Enum.Parse<ItemSlotId>(place)));

        Assert.Equal(isWorn, inventory.GetSlot(Enum.Parse<ItemSlotId>(place)).Item == item);
        if (isWorn)
            return;

        Assert.Equal(item, Trade.ItemInHand.Item);
        Assert.Equal(Text(reason switch
        {
            "broken" => Base.SystemText.InvMsg_ThisItemIsBroken,
            "class" => Base.SystemText.InvMsg_ThisCharacterHasTheWrongClassForThisItem,
            "hands" => Base.SystemText.InvMsg_NotEnoughHandsFree,
            _ => Base.SystemText.InvMsg_YouCannotEquipThisItem
        }), string.Concat(shown.GetBlocks().Select(x => x.Text)));
    }

    static readonly ItemSlotId[] HandsAndTail = [ItemSlotId.RightHand, ItemSlotId.LeftHand, ItemSlotId.Tail];

    /// <summary>
    /// Where a thing goes when somebody's picture is clicked, or why it doesn't. The rule of the original written down a second time, in its order
    /// (Find_target_body_slot_for_item, Drop_on_body_item, Do_put_item_in_char)
    /// </summary>
    (ItemSlotId Place, TextId Reason) Expected(CharacterSheet sheet, ItemData item, bool isBroken)
    {
        bool isIskai = sheet.Race == PlayerRace.Iskai;
        bool IsFree(ItemSlotId x) => sheet.Inventory.GetSlot(x).Item.IsNone;
        ItemSlotId place = item.SlotType;
        if (place == ItemSlotId.None)
            return (ItemSlotId.None, Base.SystemText.InvMsg_YouCannotEquipThisItem);
        if (place == ItemSlotId.RightHandOrTail)
            place = !IsFree(ItemSlotId.RightHand) && isIskai && IsFree(ItemSlotId.Tail) ? ItemSlotId.Tail : ItemSlotId.RightHand;
        else if (place == ItemSlotId.RightFinger && !IsFree(place) && IsFree(ItemSlotId.LeftFinger))
            place = ItemSlotId.LeftFinger;
        else if (place == ItemSlotId.LeftFinger && !IsFree(place) && IsFree(ItemSlotId.RightFinger))
            place = ItemSlotId.RightFinger;

        if (isBroken) return (ItemSlotId.None, Base.SystemText.InvMsg_ThisItemIsBroken);
        if (!item.Class.IsAllowed(sheet.PlayerClass)) return (ItemSlotId.None, Base.SystemText.InvMsg_ThisCharacterHasTheWrongClassForThisItem);
        int hands = item.Hands + HandsAndTail.Where(x => x != place && !IsFree(x)).Sum(x => _game.Assets.LoadItem(sheet.Inventory.GetSlot(x).Item).Hands);
        return hands > (isIskai ? 3 : 2) ? (ItemSlotId.None, Base.SystemText.InvMsg_NotEnoughHandsFree) : (place, TextId.None);
    }

    /// <summary>
    /// Every thing on eight people who wear ten sets of other things. A knife of the Iskai disappeared on whoever had no tail, and the second
    /// ring for the same finger changed places with the first one instead of going to the other finger
    /// </summary>
    [GameDataFact]
    public void EveryThingFindsItsPlaceTest()
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        var things = Enum.GetValues<Base.Item>().Select(x => _game.Assets.LoadItem((ItemId)x)).Where(x => x != null).ToList();
        (ItemSlotId Place, Base.Item Item)[][] sets =
        [
            [],
            [(ItemSlotId.RightHand, Base.Item.Sword)],
            [(ItemSlotId.LeftHand, Base.Item.RoundShield)],
            [(ItemSlotId.RightHand, Base.Item.Sword), (ItemSlotId.LeftHand, Base.Item.RoundShield)],
            [(ItemSlotId.RightHand, Base.Item.TwoHander)],
            [(ItemSlotId.RightHand, Base.Item.IskaiSword), (ItemSlotId.LeftHand, Base.Item.IskaiShield), (ItemSlotId.Tail, Base.Item.BigIskaiDagger)],
            [(ItemSlotId.RightHand, Base.Item.IskaiLance), (ItemSlotId.Tail, Base.Item.BigIskaiDagger)],
            [(ItemSlotId.RightFinger, Base.Item.IceRing)],
            [(ItemSlotId.LeftFinger, Base.Item.GoldRing)],
            [(ItemSlotId.RightFinger, Base.Item.IceRing), (ItemSlotId.LeftFinger, Base.Item.GoldRing), (ItemSlotId.Head, Base.Item.LeatherCap), (ItemSlotId.Neck, Base.Item.GoldChain)]
        ];

        IText shown = null;
        _game.Exchange.Attach(new HoverListener(x => shown = x ?? shown));
        var wrong = new List<string>();
        int count = 0;
        foreach (var who in (Base.PartyMember[])[Base.PartyMember.Tom, Base.PartyMember.Rainer, Base.PartyMember.Drirr, Base.PartyMember.Sira,
            Base.PartyMember.Mellthas, Base.PartyMember.Khunag, Base.PartyMember.Siobhan, Base.PartyMember.Harriet])
        {
            var id = new InventoryId((PartyMemberId)who);
            var sheet = (CharacterSheet)_game.State.GetSheet(id.ToSheetId());
            var places = sheet.Inventory.EnumerateAll().Where(x => !x.Id.Slot.IsSpecial()).ToList();
            foreach (var set in sets.Where(x => sheet.Race == PlayerRace.Iskai || x.All(y => y.Place != ItemSlotId.Tail)))
            foreach (var item in things.Where(x => set.Length == 0 || x.SlotType != ItemSlotId.None))
            foreach (bool isBroken in (bool[])[false, true])
            {
                foreach (var slot in places) slot.Clear();
                foreach (var (place, thing) in set) sheet.Inventory.GetSlot(place).Set(thing, 1);
                sheet.Inventory.Slots[0].Set(item.Id, 1, isBroken ? ItemSlotFlags.Broken : 0);
                Raise(new InventoryChangedEvent(id));
                _game.Do(new InventorySwapEvent(id, ItemSlotId.Slot0)); // Some things have something to say first
                if (Trade.ItemInHand.Item.IsNone) // Somebody doesn't want to give away the seed and the like (EventSet.InventoryItems)
                {
                    Assert.True((item.Flags & ItemFlags.PlotItem) != 0 && item.SlotType == ItemSlotId.None, $"{who} doesn't let go of {item.Id}");
                    continue;
                }

                var expected = Expected(sheet, item, isBroken);
                var before = places.ToDictionary(x => x.Id.Slot, x => x.Item);
                shown = null;
                _game.Do(new InventorySwapEvent(id, ItemSlotId.CharacterBody));

                var inHand = Trade.ItemInHand.Item;
                bool isRight = expected.Place == ItemSlotId.None
                    ? inHand == item.Id && shown != null && string.Concat(shown.GetBlocks().Select(x => x.Text)) == Text(expected.Reason)
                    : sheet.Inventory.GetSlot(expected.Place).Item == item.Id && inHand == before[expected.Place];
                isRight &= places.All(x => x.Id.Slot == expected.Place || x.Item == before[x.Id.Slot]);
                if (!isRight)
                    wrong.Add($"{who} [{string.Join(", ", set.Select(x => x.Item))}] {item.Id}{(isBroken ? "!" : "")}: not {expected.Place} {expected.Reason}, in the hand {inHand}, {string.Join(" ", places.Where(x => !x.Item.IsNone).Select(x => $"{x.Id.Slot}={x.Item}"))}, {(shown == null ? "" : string.Concat(shown.GetBlocks().Select(x => x.Text)))}");
                count++;

                foreach (var slot in places) slot.Clear(); // Empties the hand
                if (!Trade.ItemInHand.Item.IsNone)
                    _game.Do(new InventorySwapEvent(id, ItemSlotId.Slot0));
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of {count}: {string.Join("; ", wrong.Take(12))}");
        Assert.True(count > 20000, $"{count} tries");
    }

    /// <summary>With both fingers taken the clicked ring is the one that changes places</summary>
    [GameDataTheory]
    [InlineData(ItemSlotId.LeftFinger, ItemSlotId.LeftFinger)]
    [InlineData(ItemSlotId.RightFinger, ItemSlotId.RightFinger)]
    [InlineData(ItemSlotId.CharacterBody, ItemSlotId.RightFinger)]
    public void ThirdRingTest(ItemSlotId clicked, ItemSlotId place)
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        Tom.GetSlot(ItemSlotId.LeftFinger).Set(Base.Item.GoldRing, 1);
        Tom.GetSlot(ItemSlotId.RightFinger).Set(Base.Item.IceRing, 1);
        Tom.Slots[0].Set(Base.Item.FireRing, 1);
        Changed();
        var old = Tom.GetSlot(place).Item;
        Raise(new InventorySwapEvent(TomId, ItemSlotId.Slot0));
        Raise(new InventorySwapEvent(TomId, clicked));
        Assert.Equal((ItemId)Base.Item.FireRing, Tom.GetSlot(place).Item);
        Assert.Equal(old, Trade.ItemInHand.Item);
    }

    /// <summary>No thing of the game is only for men or only for women, but the rule is there (Do_put_item_in_char)</summary>
    [GameDataTheory]
    [InlineData(Genders.Male, true)]
    [InlineData(Genders.Female, false)]
    public void ThingsForOneSexTest(Genders allowed, bool isWorn)
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        var sword = _game.Assets.LoadItem(Base.Item.Sword);
        var before = sword.AllowedGender;
        IText shown = null;
        _game.Exchange.Attach(new HoverListener(x => shown = x ?? shown));
        try
        {
            sword.AllowedGender = allowed;
            Tom.Slots[0].Set(Base.Item.Sword, 1);
            Changed();
            Raise(new InventorySwapEvent(TomId, ItemSlotId.Slot0));
            Raise(new InventorySwapEvent(TomId, ItemSlotId.CharacterBody));
            Assert.Equal(isWorn, Tom.GetSlot(ItemSlotId.RightHand).Item == Base.Item.Sword);
            if (!isWorn)
                Assert.Equal(Text(Base.SystemText.InvMsg_ThisCharacterHasTheWrongGenderForThisItem), string.Concat(shown.GetBlocks().Select(x => x.Text)));
        }
        finally { sword.AllowedGender = before; }
    }

    /// <summary>In saved games of older versions somebody without a tail can wear a knife there. Nobody can see it, and it counted in fights</summary>
    [GameDataTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void HiddenTailTest(bool hasRoom)
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        Inventory Of(Base.PartySheet x) => ((CharacterSheet)_game.State.GetSheet(x)).Inventory;
        foreach (var x in (Base.PartySheet[])[Base.PartySheet.Tom, Base.PartySheet.Drirr])
        {
            Of(x).GetSlot(ItemSlotId.RightHand).Clear();
            Of(x).GetSlot(ItemSlotId.Tail).Set(Base.Item.BradirsStiletto, 1);
        }

        for (int i = 0; i < (int)ItemSlotId.NormalSlotCount; i++)
            if (hasRoom && i == 3) Tom.Slots[i].Clear(); else Tom.Slots[i].Set(Base.Item.LargeDagger, 1);

        Raise(new SaveGameEvent(SaveSlot, "tail"));
        try
        {
            Raise(new LoadGameEvent(SaveSlot));
            _game.Run(1);
        }
        finally { File.Delete(_game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{SaveSlot:D3}")); }

        Assert.True(Of(Base.PartySheet.Tom).GetSlot(ItemSlotId.Tail).Item.IsNone);
        Assert.Equal((ItemId)Base.Item.BradirsStiletto, Tom.GetSlot(hasRoom ? (ItemSlotId)3 : ItemSlotId.RightHand).Item);
        Assert.Equal((ItemId)Base.Item.BradirsStiletto, Of(Base.PartySheet.Drirr).GetSlot(ItemSlotId.Tail).Item); // He has one
    }

    /// <summary>A machine makes a longer blade of the one that is used. It also takes the one in the hand (Change_Used_Item_event)</summary>
    [GameDataFact]
    public void WornBladeIsUsedUpTest()
    {
        GoTo(Base.Map.DeviceMakerDungeon2D, 229, 76);
        var worn = Tom.GetSlot(_game.Assets.LoadItem(Base.Item.Knife).SlotType).Set(Base.Item.Knife, 1);
        Changed();
        UseItemTests.Use(_game, 229, 74, Base.Item.Knife);
        _game.Run(3);
        Assert.True(worn.Item.IsNone);
        Assert.Equal((0, 1), (Count(Base.Item.Knife), Count(Base.Item.ShortDagger)));
        Assert.True(Tom.BackpackSlots.Any(x => x.Item == (ItemId)Base.Item.ShortDagger));
    }

    /// <summary>A knife in the hand leaves no place in the backpack when it is gone. The longer blade needs one, so something else has to go</summary>
    [GameDataFact]
    public void WornBladeAndAFullBackpackTest()
    {
        GoTo(Base.Map.DeviceMakerDungeon2D, 229, 76);
        Tom.GetSlot(_game.Assets.LoadItem(Base.Item.Knife).SlotType).Set(Base.Item.Knife, 1);
        foreach (var slot in Tom.BackpackSlots)
            slot.Set(Base.Item.Sword, 1);
        Changed();
        _game.Observer.Seen.Clear();
        UseItemTests.Use(_game, 229, 74, Base.Item.Knife);
        for (int i = 0; i < 5; i++)
        {
            Raise(new DismissMessageEvent());
            _game.Run(1);
        }

        Assert.Equal((0, 1, 23), (Count(Base.Item.Knife), Count(Base.Item.ShortDagger), Count(Base.Item.Sword)));
        Assert.Contains(_game.Observer.Seen.OfType<ShowMessageEvent>(), x => x.Text != null && string.Concat(x.Text.GetBlocks().Select(b => b.Text)).Contains(_game.Assets.LoadStringSafe(_game.Assets.LoadItem(Base.Item.Sword).Name), StringComparison.Ordinal));
    }

    [GameDataFact]
    public void HeapNeedsRoomForTheNewThingTest()
    {
        foreach (bool isFull in new[] { true, false })
        {
            GoTo(Base.Map.DeviceMakerDungeon2D, 65, 200);
            foreach (var slot in Tom.BackpackSlots.Skip(isFull ? 1 : 2))
                slot.Set(Base.Item.Sword, 1);
            Tom.Slots[0].Set(Base.Item.BucketOfWater, 3);
            Changed();
            UseItemTests.Use(_game, 64, 200, Base.Item.BucketOfWater);
            Assert.Equal(isFull ? (3, 0) : (2, 1), (Count(Base.Item.BucketOfWater), Count(Base.Item.Bucket4)));
            Assert.Equal(isFull, _game.Observer.Texts.Contains(Text(Base.SystemText.InvPopup_XHasNoSpaceLeft, "Tom")));
        }
    }

    [GameDataFact]
    public void NothingIsMissingInTheFileTest()
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        var path = _game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{SaveSlot}");
        try
        {
            foreach (var slot in Tom.BackpackSlots)
                slot.Set(Base.Item.Dagger, 1);
            var ring = Tom.GetSlot(ItemSlotId.RightFinger).Set(Base.Item.WhiteRing, 1);
            ring.Set(Base.Item.StrengthAmulet, 1); // Doesn't matter where it is
            Changed();
            Raise(new InventoryOpenEvent(Base.PartyMember.Tom));

            // The amulet lies in the place of a dagger, and nobody has room for the dagger
            Raise(new InventoryPickupEvent(1, TomId, ItemSlotId.RightFinger));
            Raise(new InventorySwapEvent(TomId, (ItemSlotId)3));
            ring.Set(Base.Item.WhiteRing, 1);
            Assert.Equal((ItemId)Base.Item.Dagger, Trade.ItemInHand.Item);

            Raise(new SaveGameEvent(SaveSlot, "test"));
            _game.Run(0.5f);
            Assert.False(File.Exists(path));
            Assert.Single(_game.Observer.Texts); // The player is told

            // He is also told why the screen doesn't close
            Raise(new InventoryCloseEvent());
            Assert.Contains(Text(Base.SystemText.MapPopup_NoSpaceLeft), _game.Observer.Texts);
            Assert.Equal(UAlbion.Game.Scenes.SceneId.Inventory, _game.Scene);

            Tom.Slots[7].Clear();
            Raise(new SaveGameEvent(SaveSlot, "test"));
            _game.Run(0.5f);
            Assert.True(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".words");
        }
    }

    /// <summary>Weapons that fly to their right place are already there for everybody else</summary>
    [GameDataFact]
    public void FlyingThingsBelongToSomebodyTest()
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        var place = _game.Assets.LoadItem(Base.Item.Sword).SlotType;
        var hand = Tom.GetSlot(place).Set(Base.Item.Dagger, 1);
        var sword = Tom.Slots[2].Set(Base.Item.Sword, 1);
        var other = Tom.Slots[3].Set(Base.Item.Knife, 1);
        Tom.Slots[4].Set(Base.Item.Knife, 1);
        Changed();
        Raise(new InventoryOpenEvent(Base.PartyMember.Tom));
        Raise(new InventoryPickupEvent(1, TomId, sword.Id.Slot));

        int flights = 0;
        _game.Exchange.Attach(new FlightListener(() => flights++));
        Raise(new InventorySwapEvent(TomId, ItemSlotId.Head)); // Nobody wears a sword there
        Assert.True(flights > 0);
        Assert.Equal(((ItemId)Base.Item.Sword, (ItemId)Base.Item.Dagger), (hand.Item, Trade.ItemInHand.Item));

        Raise(new InventorySwapEvent(TomId, other.Id.Slot)); // Before they have arrived
        _game.Run(2);
        Assert.Equal((1, 1, 1), (Count(Base.Item.Sword), Count(Base.Item.Dagger), Count(Base.Item.Knife)));
        Assert.Equal((ItemId)Base.Item.Knife, Trade.ItemInHand.Item);
    }

    class FlightListener : Component { public FlightListener(Action action) => On<LinearItemTransitionEvent>(_ => action()); }

    [GameDataFact]
    public void MenuDisappearsWithItsGameTest()
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        var input = new InputManager();
        var menu = new ContextMenu();
        _game.Exchange.Attach(input).Attach(menu);
        Raise(new PushInputModeEvent(InputMode.World2D));

        bool IsOpen() => ConversationPlayer.Descendants(menu).Any();
        void Open() => Raise(new ContextMenuEvent(default, new LiteralText("Menu"), [new ContextMenuOption(new LiteralText("Something"), null, ContextMenuGroup.Actions)]));
        Open();
        Assert.True(IsOpen());
        Assert.Equal(InputMode.ContextMenu, input.InputMode);
        Raise(new SessionEndingEvent());
        Assert.False(IsOpen());
        Assert.Equal(InputMode.World2D, input.InputMode);

        Open();
        Raise(new CloseWindowEvent()); // Escape
        Assert.False(IsOpen());
    }

    /// <summary>"It's too dangerous here!" stayed on the screen for hours, on the next maps as well</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReasonDisappearsWithItsMenuTest(bool byAnotherChoice)
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        IText shown = null;
        var menu = new ContextMenu();
        _game.Exchange.Attach(new HoverListener(x => shown = x)).Attach(menu);
        Raise(new ContextMenuEvent(default, new LiteralText("Menu"),
        [
            new ContextMenuOption(new LiteralText("Not now"), new HoverTextEvent(new LiteralText("Why")), ContextMenuGroup.Actions, true),
            new ContextMenuOption(new LiteralText("Now"), new StopClockEvent(), ContextMenuGroup.Actions)
        ]));

        void Click(int number)
        {
            var button = ConversationPlayer.Descendants(menu).OfType<Button>().ElementAt(number);
            button.Receive(new HoverEvent(), null);
            button.Receive(new UiLeftClickEvent(), null);
            button.Receive(new UiLeftReleaseEvent(), null);
        }

        Click(0);
        Assert.NotNull(shown);
        if (byAnotherChoice)
            Click(1);
        else
            Raise(new CloseWindowEvent()); // Escape
        Assert.Empty(ConversationPlayer.Descendants(menu));
        Assert.Null(shown);
    }

    class HoverListener : Component { public HoverListener(Action<IText> action) => On<HoverTextEvent>(e => action(e.Source)); }

    /// <summary>Escape means the question, not the map behind it</summary>
    [GameDataFact]
    public void QuestionHasItsOwnKeysTest()
    {
        GoTo(Base.Map.DeviceMakerDungeon2D, 65, 200);
        var input = new InputManager();
        _game.Exchange.Attach(input);
        Raise(new PushInputModeEvent(InputMode.World2D));
        Raise(new TriggerMapTileEvent(TriggerType.UseItem, 64, 200));
        Assert.Single(_game.Windows.OfType<ItemPromptDialog>());
        Assert.Equal(InputMode.Question, input.InputMode);

        var keys = File.ReadAllText(Path.Combine(GameDataFactAttribute.BasePath, "mods", "Common", "input.json"));
        var section = keys[keys.IndexOf("\"Question\"", StringComparison.Ordinal)..];
        Assert.Matches("\"Question\": \\{\\s*\"Escape\": \"cancel_question\"", section);

        Raise(new CancelQuestionEvent());
        Assert.Empty(_game.Windows.OfType<ItemPromptDialog>());
        Assert.Equal(InputMode.World2D, input.InputMode);
    }

    /// <summary>The same for the list of spells, for who shall have something, for numbers and other lists. Escape opened the main menu above them</summary>
    [GameDataTheory]
    [InlineData("spell")]
    [InlineData("person")]
    [InlineData("number")]
    [InlineData("list")]
    public void EveryQuestionHasItsOwnKeysTest(string kind)
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        var input = new InputManager();
        _game.Exchange.Attach(input);
        Raise(new PushInputModeEvent(InputMode.World3D));

        bool isAnswered = false;
        async void Ask<T>(IQueryEvent<T> question)
        {
            await _game.Exchange.RaiseQueryA(question, null);
            isAnswered = true;
        }

        switch (kind)
        {
            case "spell": Ask(new SpellPromptEvent([new SpellChoice(_game.Assets.LoadSpell(SpellId.From(Base.Spell.LightHealing)), SpellState.Possible, 50, 3, 0)])); break;
            case "person": Ask(new PartyMemberPromptEvent((TextId)Base.SystemText.PartySelect_WhoShouldLeadThePartyNow, [(PartyMemberId)Base.PartyMember.Tom])); break;
            case "number": Ask(new NumericPromptEvent((TextId)Base.SystemText.MapPopup_WaitForHowManyHours, 0, 23)); break;
            case "list": Ask(new ListPromptEvent((TextId)Base.SystemText.MapPopup_ReallyRest, [new ListPromptOption(new LiteralText("Something"))])); break;
        }

        Assert.Single(_game.Windows.OfType<QuestionDialog>());
        Assert.Equal(InputMode.Question, input.InputMode);
        Raise(new CancelQuestionEvent());
        Assert.Empty(_game.Windows.OfType<QuestionDialog>());
        Assert.Equal(InputMode.World3D, input.InputMode);
        Assert.True(isAnswered);
    }

    /// <summary>1000 g for every point of strength are too much already. The party neither walks nor turns then, and is told why</summary>
    [GameDataFact]
    public void TooMuchWeightStopsThePartyTest()
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        var tom = _game.Party.Leader;
        var stone = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Item).Select(x => _game.Assets.LoadItem(x)).First(x => x is { Weight: 1000 });
        (int, int) Place() => _game.Exchange.Resolve<UAlbion.Game.IMapManager>().Current.PartyPosition;
        UAlbion.Formats.Direction Looks() => _game.Exchange.Resolve<UAlbion.Game.IMapManager>().Current.PartyDirection;
        void Load(int amount)
        {
            Tom.Rations.Amount = Tom.Gold.Amount = 0; // They weigh something too
            foreach (var x in Tom.Slots.Take(24)) x.Clear();
            for (int i = 0; amount > 0; i++, amount -= 99) Tom.Slots[i].Set(stone.Id, (ushort)Math.Min(amount, 99));
            Changed();
            _game.Observer.Texts.Clear();
        }

        void Walk(int x, int y) { for (int i = 0; i < 20; i++) { Raise(new UAlbion.Formats.ScriptEvents.PartyMoveEvent(x, y)); _game.Run(1 / 30f); } }

        Load(0);
        int free = (tom.Effective.MaxWeight - tom.Effective.TotalWeight) / 1000;
        Assert.Equal(0, (tom.Effective.MaxWeight - tom.Effective.TotalWeight) % 1000); // So the limit can be reached exactly
        Load(free);
        Assert.Equal(tom.Effective.MaxWeight, tom.Effective.TotalWeight);
        var (place, direction) = (Place(), Looks());
        foreach (var (x, y) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) Walk(x, y);
        Assert.Equal((place, direction), (Place(), Looks()));
        Assert.NotEmpty(_game.Observer.Texts); // Why

        Load(free - 1);
        foreach (var (x, y) in new[] { (1, 0), (-1, 0), (0, 1) }) Walk(x, y);
        Assert.NotEqual((place, direction), (Place(), Looks()));
    }

    /// <summary>They are used up, and shown for good. A second one is refused</summary>
    [GameDataFact]
    public void SpecialItemsAreUsedUpTest()
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        foreach (var (item, flag, text) in new (ItemId, ActiveItems, TextId)[]
        {
            (Base.Item.Clock, ActiveItems.Clock, Base.SystemText.SpecialItem_TheClockHasBeenActivated),
            (Base.Item.Compass, ActiveItems.Compass, Base.SystemText.SpecialItem_TheCompassHasBeenActivated),
            (Base.Item.MonsterEye, ActiveItems.MonsterEye, Base.SystemText.SpecialItem_TheMonsterEyeHasBeenActivated),
        })
        {
            var (first, second, broken) = (Tom.Slots[0].Set(item, 1), Tom.Slots[1].Set(item, 1), Tom.Slots[2].Set(item, 1, ItemSlotFlags.Broken));
            Assert.Equal((TextId)Base.SystemText.InvMsg_ItemIsBroken, Trade.WhyNotActivateSpecial(broken.Id));
            Assert.True(Trade.WhyNotActivateSpecial(first.Id).IsNone);
            Raise(new ActivateItemEvent(first.Id));
            Assert.True(first.Item.IsNone);
            Assert.True((_game.State.ActiveItems & flag) != 0);
            Assert.Equal(Text(text), _game.Observer.Texts.Last());

            Assert.Equal((TextId)Base.SystemText.InvMsg_ThisItemIsAlreadyActivated, Trade.WhyNotActivateSpecial(second.Id));
            Raise(new ActivateItemEvent(second.Id));
            Assert.Equal(item, second.Item);
        }
    }

    /// <summary>The original asks "whose item" and "which item" for spells with such a target. There is only one, and nobody can learn it</summary>
    [GameDataFact]
    public void NoSpellIsCastOnAThingTest() =>
        Assert.Equal(["Spell.Unused158"], AssetMapping.Global.EnumerateAssetsOfType(AssetType.Spell).ToList()
            .Where(x => _game.Assets.LoadSpell(x) is { } spell && (spell.Targets & SpellTargets.Unk6) != 0).Select(x => x.ToString()));

    /// <summary>What magic has found out: the second page, and what a curse does</summary>
    [GameDataFact]
    public void ExaminedThingsTellMoreTest()
    {
        GoTo(Base.Map.TorontoBegin, 33, 77);
        var item = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Item).Select(x => _game.Assets.LoadItem(x))
            .First(x => x is { Protection: > 0, AttributeBonus: > 0 } && (x.Flags & ItemFlags.Cursed) != 0);

        _game.Exchange.Attach(new InventoryInspector());
        var inspector = (Component)_game.Exchange.Resolve<UAlbion.Game.Gui.IDialogManager>();
        List<string> Lines()
        {
            Raise(new LayoutEvent());
            return ConversationPlayer.Descendants(inspector).OfType<UiTextLine>().Select(x => string.Concat(ConversationPlayer.Descendants(x).Select(y => y.ToString()).Prepend(x.ToString()))).ToList();
        }

        void Show(ItemSlotFlags flags) => Raise(new InventoryExamineEvent(item.Id) { Slot = Tom.Slots[0].Set(item.Id, 1, flags) });
        void Close() { foreach (var x in ConversationPlayer.Descendants(inspector).OfType<Dialog>().ToList()) ((Component)x).Remove(); }

        Show(ItemSlotFlags.Cursed); // Nobody knows yet
        var harmless = Lines();
        Assert.Contains(harmless, x => x.Contains($"{item.Protection}", StringComparison.Ordinal) && !x.Contains($"-{item.Protection}", StringComparison.Ordinal));
        Assert.DoesNotContain(harmless, x => x.Contains($"-{item.Protection}", StringComparison.Ordinal));
        Assert.Single(ConversationPlayer.Descendants(inspector).OfType<InventoryDetailsDialog>());
        Close();

        Show(ItemSlotFlags.Cursed | ItemSlotFlags.ExtraInfo);
        Assert.Contains(Lines(), x => x.Contains($"-{item.Protection}", StringComparison.Ordinal));
        var buttons = ConversationPlayer.Descendants(inspector).OfType<Button>().ToList();
        Assert.Equal(2, buttons.Count); // OK, and more
        buttons[1].Receive(new HoverEvent(), null);
        buttons[1].Receive(new UiLeftClickEvent(), null);
        buttons[1].Receive(new UiLeftReleaseEvent(), null);
        Assert.Single(ConversationPlayer.Descendants(inspector).OfType<InventoryMoreDetailsDialog>());
        Assert.Contains(Lines(), x => x.Contains($"-{item.AttributeBonus}", StringComparison.Ordinal));
    }
}
