using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Events.Transitions;
using UAlbion.Game.Input;
using UAlbion.Game.Text;

namespace UAlbion.Game.State.Player;

// TODO: Refactor / break this class up if possible
public class InventoryManager : GameServiceComponent<IInventoryManager>, IInventoryManager
{
    readonly Func<InventoryId, Inventory> _getInventory;
    readonly Func<ItemId, ItemData> _getItem;
    readonly ItemSlot _hand = new(new InventorySlotId(InventoryType.Temporary, 0, ItemSlotId.None));
    InventorySlotId? _handSource; // Where the thing in the hand was taken from

    ItemSlot GetSlot(InventorySlotId id) => _getInventory(id.Id)?.GetSlot(id.Slot);
    public ReadOnlyItemSlot ItemInHand { get; }
    public InventoryManager(Func<InventoryId, Inventory> getInventory, Func<ItemId, ItemData> getItem)
    {
        _getInventory = getInventory ?? throw new ArgumentNullException(nameof(getInventory));
        _getItem = getItem ?? throw new ArgumentNullException(nameof(getItem));

        OnAsync<InventoryReturnItemInHandEvent>(_ => ReturnItemInHand());
        OnAsync<InventoryDestroyItemInHandEvent>(_ =>
        {
            if (_hand.Amount > 1)
            {
                _hand.Amount--;
                return ReturnItemInHand(); // The rest of the heap
            }

            _hand.Clear();
            SetCursor(); // Otherwise its picture would stay on the pointer
            return AlbionTask.CompletedTask;
        });
        OnAsync<InventorySwapEvent>(OnSlotEvent);
        OnAsync<InventoryPickupEvent>(OnSlotEvent);
        On<InventoryGiveItemEvent>(OnGiveItem);
        OnAsync<InventorySellEvent>(OnBuyFromMerchant);
        OnAsync<InventorySellToMerchantEvent>(OnSellToMerchant);
        On<MerchantEvent>(e => _merchant = e);
        On<InventoryClosedEvent>(_ => _merchant = null);
        On<SessionEndingEvent>(_ =>
        {
            _merchant = null;
            if (_hand.Item.IsNone)
                return;

            _hand.Clear(); // It belongs to the previous game
            SetCursor();
        });
        OnAsync<InventoryDiscardEvent>(OnDiscard);
        On<SetInventorySlotUiPositionEvent>(OnSetSlotUiPosition);
        On<ActivateItemEvent>(OnActivateItem);
        On<ActivateItemSpellEvent>(OnActivateItemSpell);
        OnAsync<DrinkItemEvent>(OnDrinkItem);
        OnAsync<ReadItemEvent>(OnReadItem);
        OnAsync<UseItemEvent>(OnUseItem);
        OnAsync<ReadSpellScrollEvent>(OnReadSpellScroll);
        On<ConsumeItemSlotChargeEvent>(OnConsumeSlotCharge);
        On<UseUpItemEvent>(OnUseUpItem);
        On<BreakInventorySlotEvent>(OnBreakSlot);
        On<RepairInventorySlotEvent>(OnRepairSlot);
        On<IdentifyInventorySlotEvent>(OnIdentifySlot);
        On<RechargeInventorySlotEvent>(OnRechargeSlot);
        On<DestroyCursedEquipmentEvent>(OnDestroyCursed);
        On<TakeOffEverythingEvent>(OnTakeOffEverything);

        ItemInHand = new ReadOnlyItemSlot(_hand);
    }

    public bool PutItemInHandBack()
    {
        if (_hand.Item.IsNone)
            return false;

        _ = ReturnItemInHand();
        return true;
    }

    /// <summary>
    /// The original doesn't let anybody leave the screen while there is something in his hand, and puts it back with the
    /// right button. Here it goes back by itself: to where it was taken from or, when there is something else by now, to
    /// the nearest free place. Nobody is asked whether it is too heavy for him. It stays in the hand if there is no room.
    /// </summary>
    async AlbionTask ReturnItemInHand()
    {
        if (_hand.Item.IsNone)
            return;

        if (_handSource is { } source && GetSlot(source) is { } slot
            && slot.CanCoalesce(_hand, _getItem)
            && DoesSlotAcceptItemInHand(source.Id, source.Slot)
            && (!source.Slot.IsBodyPart() || await CanPutInto(slot))) // Whoever puts it on again could be forbidden to
        {
            slot.TransferFrom(_hand, null, _getItem);
            ApplyCurseOnEquip(slot);
            Update(source.Id);
        }

        var others = TryResolve<IParty>()?.StatusBarOrder.Select(x => new InventoryId(x.Id)) ?? [];
        foreach (var id in others.Prepend(_handSource?.Id ?? _hand.Id.Id))
        {
            if (_hand.Item.IsNone)
                break;

            if (id.Type is not (InventoryType.Temporary or InventoryType.Merchant) && _getInventory(id) is { } inventory && PutAway(inventory))
                Update(id);
        }

        SetCursor();
    }

    // Returns whether at least a part of it found a place
    bool PutAway(Inventory inventory)
    {
        var slots = _hand.Item.Type switch
        {
            AssetType.Gold => [inventory.Gold],
            AssetType.Rations => [inventory.Rations],
            _ => inventory.BackpackSlots
                .Where(x => x.CanCoalesce(_hand, _getItem))
                .OrderBy(x => x.Item.IsNone ? 1 : 0) // Heaps first
                .ToArray()
        };

        int before = _hand.Amount;
        foreach (var slot in slots)
            if (!_hand.Item.IsNone)
                slot.TransferFrom(_hand, null, _getItem);

        return _hand.Amount != before;
    }

    void OnSetSlotUiPosition(SetInventorySlotUiPositionEvent e)
    {
        var inventory = _getInventory(e.InventorySlotId.Id);
        inventory.SetSlotUiPosition(e.InventorySlotId.Slot, new Vector2(e.X, e.Y));
    }

    public InventoryAction GetInventoryAction(InventorySlotId id)
    {
        var slot = GetSlot(id);
        if (slot == null || slot.Id.Slot == ItemSlotId.None)
            return InventoryAction.Nothing;

        // Merchant stock is never free to grab — buying goes through the "Sell" context option
        // (InventorySellEvent → OnBuyFromMerchant), which charges gold. Block the drag-pickup.
        if (id.Id.Type == InventoryType.Merchant)
            return InventoryAction.Nothing;

        return (_hand.Item.Type, slot.Item.Type) switch
        {
            (AssetType.None, AssetType.None) => InventoryAction.Nothing,
            (AssetType.None, _) => InventoryAction.Pickup,
            (AssetType.Gold, AssetType.Gold) => InventoryAction.Coalesce,
            (AssetType.Rations, AssetType.Rations) => InventoryAction.Coalesce,
            (AssetType.Gold, AssetType.None) =>
                id.Slot == ItemSlotId.Gold
                    ? InventoryAction.PutDown
                    : InventoryAction.Nothing,
            (AssetType.Rations, AssetType.None) => 
                id.Slot == ItemSlotId.Rations
                    ? InventoryAction.PutDown
                    : InventoryAction.Nothing,
            (AssetType.Item, AssetType.None) => InventoryAction.PutDown,
            (AssetType.Item, AssetType.Item) when slot.CanCoalesce(_hand, _getItem) =>
                slot.Amount >= ItemSlot.MaxItemCount
                    ? InventoryAction.NoCoalesceFullStack
                    : InventoryAction.Coalesce,
            (AssetType.Item, AssetType.Item) => InventoryAction.Swap,
            _ => InventoryAction.Nothing
        };
    }

    void Update(InventoryId id) => Raise(new InventoryChangedEvent(id));

    // Let the scripts know that an item is about to be moved, they may not allow it.
    async AlbionTask<bool> IsMoveAllowed(ActionType type, InventoryId owner, ItemId itemId)
    {
        var actions = TryResolve<IEventActionManager>();
        if (actions == null || itemId.Type != AssetType.Item)
            return true;

        // Chests don't act, whoever stands in front of them does
        var leader = TryResolve<IParty>()?.Leader?.Id ?? PartyMemberId.None;
        var actor = owner.Type == InventoryType.Player ? new PartyMemberId(AssetType.PartyMember, owner.Id) : leader;
        return await actions.Perform(new EventAction(type, (byte)(_getItem(itemId)?.TypeId ?? 0), itemId)
        {
            Actor = actor.IsNone ? ActionActor.None : ActionActor.PartyMember,
            ActorId = actor,
            Deed = () => AlbionTask.FromResult(true)
        });
    }

    async AlbionTask<bool> CanTakeFrom(ItemSlot slot)
    {
        if (slot.Id.Id.Type != InventoryType.Player || slot.Item.Type != AssetType.Item || !CanItemBeTaken(slot))
            return true; // Cursed items are refused later on

        if (TryResolve<IParty>() is { } party && party[new PartyMemberId(AssetType.PartyMember, slot.Id.Id.Id)] == null)
            return true; // He has left the party and doesn't need it any more

        var item = slot.Item;
        var type = slot.Id.Slot.IsBodyPart() ? ActionType.UnequipItem : ActionType.DropItem;
        return await IsMoveAllowed(type, slot.Id.Id, item)
            && slot.Item == item; // A script could have changed the slot
    }

    async AlbionTask<bool> CanPutInto(ItemSlot slot)
    {
        ActionType? type = slot.Id.Id.Type switch
        {
            InventoryType.Player when slot.Id.Slot.IsBodyPart() => ActionType.EquipItem,
            InventoryType.Chest => ActionType.PlacedItemInChest,
            _ => null
        };

        var item = _hand.Item;
        return type == null
            || await IsMoveAllowed(type.Value, slot.Id.Id, item) && _hand.Item == item;
    }

    void PickupItem(ItemSlot slot, ushort? quantity)
    {
        if (!CanItemBeTaken(slot))
        {
            ShowCannotTakeMessage(slot);
            return;
        }

        _hand.TransferFrom(slot, quantity, _getItem);
        _handSource = slot.Id;
    }

    void ShowCannotTakeMessage(ItemSlot slot)
    {
        // CanItemBeTaken currently only blocks on cursed equipped items; if that ever expands,
        // pick a more specific message here. Surface the same hover text the original engine
        // shows when you try to pull a cursed item off a character.
        if (slot.Item.Type != AssetType.Item)
            return;
        var tf = Resolve<ITextFormatter>();
        Raise(new HoverTextEvent(tf.Format(Base.SystemText.InvMsg_ThisItemIsCursed)));
    }

    const int Hands = 2;
    const int HandsOfIskai = 3; // The tail is one more
    static readonly ItemSlotId[] HandSlots = [ItemSlotId.RightHand, ItemSlotId.LeftHand, ItemSlotId.Tail];

    /// <summary>
    /// Why somebody can't wear the thing in the hand, or None if he can. Broken things have to be repaired first, and nobody
    /// has more hands than his things need, as in the original (Do_put_item_in_char). Races don't matter there either.
    /// </summary>
    TextId WhyNotWear(ICharacterSheet sheet, ItemSlotId slotId, ItemData item)
    {
        if ((_hand.Flags & ItemSlotFlags.Broken) != 0)
            return Base.SystemText.InvMsg_ThisItemIsBroken;
        if (!item.Class.IsAllowed(sheet.PlayerClass))
            return Base.SystemText.InvMsg_ThisCharacterHasTheWrongClassForThisItem;

        var gender = sheet.Gender switch
        {
            Gender.Male => Genders.Male,
            Gender.Female => Genders.Female,
            Gender.Neuter => Genders.Neutral,
            _ => item.AllowedGender
        };
        if (gender != 0 && (item.AllowedGender & gender) == 0)
            return Base.SystemText.InvMsg_ThisCharacterHasTheWrongGenderForThisItem;

        // What he wears at this place is taken off
        bool isIskai = sheet.Race == PlayerRace.Iskai;
        int hands = item.Hands;
        foreach (var place in isIskai ? HandSlots : HandSlots.Where(x => x != ItemSlotId.Tail))
            if (place != slotId && sheet.Inventory.GetSlot(place) is { Item.Type: AssetType.Item } worn)
                hands += _getItem(worn.Item).Hands;

        return hands > (isIskai ? HandsOfIskai : Hands) ? Base.SystemText.InvMsg_NotEnoughHandsFree : TextId.None;
    }

    /// <summary>
    /// Where somebody can wear a thing, the usual place first (Find_target_body_slot_for_item). A ring fits on both hands, and what Iskai
    /// hold with the tail everybody else takes into the right hand. The others have no tail: nobody would see it there again.
    /// </summary>
    static ItemSlotId[] PlacesFor(ICharacterSheet sheet, ItemData item) => item.SlotType switch
    {
        ItemSlotId.RightHandOrTail => sheet.Race == PlayerRace.Iskai ? [ItemSlotId.RightHand, ItemSlotId.Tail] : [ItemSlotId.RightHand],
        ItemSlotId.RightFinger => [ItemSlotId.RightFinger, ItemSlotId.LeftFinger],
        ItemSlotId.LeftFinger => [ItemSlotId.LeftFinger, ItemSlotId.RightFinger],
        var x => x.IsBodyPart() ? [x] : []
    };

    /// <summary>
    /// The place that was clicked if it is free, otherwise the first free one. If there is none the thing changes places with another. The original
    /// doesn't look at what was clicked, but nobody clicks on the ring that he wants to keep
    /// </summary>
    static ItemSlotId FindPlace(ICharacterSheet sheet, ItemSlotId clicked, ItemData item)
    {
        var places = PlacesFor(sheet, item);
        if (places.Contains(clicked) && sheet.Inventory.GetSlot(clicked).Item.IsNone)
            return clicked;

        foreach (var place in places)
            if (sheet.Inventory.GetSlot(place).Item.IsNone)
                return place;

        return places.Contains(clicked) ? clicked : places.Length == 0 ? ItemSlotId.None : places[0];
    }

    /// <summary>Tells why the thing in the hand can't be worn by the one whose picture was clicked</summary>
    void ShowWhyNotWear(InventorySlotId id)
    {
        if (id.Id.Type != InventoryType.Player || !id.Slot.IsBodyPart() || _hand.Item.Type != AssetType.Item)
            return;

        var item = _getItem(_hand.Item);
        var sheet = Resolve<IGameState>().GetSheet(id.Id.ToSheetId());
        var place = FindPlace(sheet, id.Slot, item);
        IsRefused(place == ItemSlotId.None ? Base.SystemText.InvMsg_YouCannotEquipThisItem : WhyNotWear(sheet, place, item));
    }

    bool DoesSlotAcceptItemInHand(InventoryId id, ItemSlotId slotId)
    {
        switch (_hand?.Item.Type ?? AssetType.None)
        {
            case AssetType.None: return true;
            case AssetType.Gold: return slotId == ItemSlotId.Gold;
            case AssetType.Rations: return slotId == ItemSlotId.Rations;
            case AssetType.Item when slotId < ItemSlotId.NormalSlotCount || id.Type == InventoryType.CombatLoot && !slotId.IsSpecial(): return true;
            case AssetType.Item when id.Type != InventoryType.Player: return false;
            case AssetType.Item:
            {
                var item = _getItem(_hand!.Item);
                var state = Resolve<IGameState>();
                var sheet = state.GetSheet(id.ToSheetId());
                return PlacesFor(sheet, item).Contains(slotId) && WhyNotWear(sheet, slotId, item).IsNone;
            }

            default:
                throw new InvalidOperationException($"Unexpected item type in hand: {_hand?.GetType()}");
        }
    }

    ItemSlotId GetBestSlot(InventorySlotId id)
    {
        if (_hand.Item.Type == AssetType.Gold) return ItemSlotId.Gold;
        if (_hand.Item.Type == AssetType.Rations) return ItemSlotId.Rations;
        if (_hand.Item.Type != AssetType.Item) return id.Slot; // Shouldn't be possible

        if (id.Id.Type != InventoryType.Player || !id.Slot.IsBodyPart())
            return ItemSlotId.None;

        var state = Resolve<IGameState>();
        var sheet = state.GetSheet(id.Id.ToSheetId());
        var item = _getItem(_hand.Item);

        var place = FindPlace(sheet, id.Slot, item);
        return place != ItemSlotId.None && WhyNotWear(sheet, place, item).IsNone ? place : ItemSlotId.None;
    }

    static bool CanItemBeTaken(ItemSlot slot)
    {
        // Vital plot items can be moved between members but never discarded (the
        // discard path blocks ItemFlags.PlotItem); cursed equipped gear can't be taken.
        switch (slot.Item.Type)
        {
            case AssetType.Gold:
            case AssetType.Rations: return true;
            case AssetType.Item:
                bool curseActive = (slot.Flags & ItemSlotFlags.Cursed) != 0 &&
                                   slot.Id.Slot.IsBodyPart();
                return !curseActive;
            default: return true;
        }
    }

    // ------------------------------------------------------------------ merchants

    MerchantEvent _merchant; // While his shop is open
    public MerchantEvent ActiveMerchant => _merchant;
    int MerchantPercent => _merchant?.PricePercent ?? MerchantPricing.DefaultPercent;
    const int AskForUnlimited = 255;

    // Whoever's things are on the screen gets what is bought, even if someone else leads the party
    InventoryId Buyer => Resolve<IGameState>().CurrentInventory is { } sheet
        ? new InventoryId(sheet.Id)
        : new InventoryId(Resolve<IParty>().Leader.Id);

    static int GetRoom(ItemSlot slot, ItemId item, bool canStack) =>
        slot.Item.IsNone ? canStack ? ItemSlot.MaxItemCount : 1
        : slot.Item == item && canStack && slot.Amount < ItemSlot.MaxItemCount ? ItemSlot.MaxItemCount - slot.Amount
        : 0;

    int GetRoomInBackpack(InventoryId id, ItemData item) =>
        _getInventory(id).BackpackSlots.Sum(x => GetRoom(x, item.Id, item.IsStackable));

    // Merchants put everything of the same kind together
    static int GetRoomAtMerchant(Inventory merchant, ItemId item) => merchant.BackpackSlots.Sum(x => GetRoom(x, item, true));

    /// <summary>The reason why something can't be bought, or none</summary>
    public TextId WhyNotBuy(InventorySlotId id)
    {
        var item = _getItem(GetSlot(id).Item);
        bool isFull = ReadVar(V.User.Debug.OriginalFaults)
            ? _getInventory(Buyer).BackpackSlots.All(x => !x.Item.IsNone) // Doesn't look at what fits onto a heap
            : GetRoomInBackpack(Buyer, item) == 0;

        if (isFull)
            return Base.SystemText.Shop_XHasNoSpaceLeft;

        return MerchantPricing.BuyPrice(item.Value, MerchantPercent) > Resolve<IParty>().TotalGold
            ? Base.SystemText.Shop_ThisIsTooExpensive
            : TextId.None;
    }

    /// <summary>The reason why the merchant doesn't want something, or none</summary>
    public TextId WhyNotSell(InventorySlotId id)
    {
        var slot = GetSlot(id);
        var item = _getItem(slot.Item);
        if ((item.Flags & ItemFlags.PlotItem) != 0) return Base.SystemText.InvMsg_ThisIsAVitalItem;
        if ((slot.Flags & ItemSlotFlags.Broken) != 0) return Base.SystemText.Shop_YouCannotSellBrokenThings;
        if (GetRoomAtMerchant(_getInventory((InventoryId)_merchant.MerchantId), item.Id) == 0) return Base.SystemText.Shop_TheMerchantHasNoStorageRoomLeft;
        if (MerchantPricing.IsUseless(item.Value, MerchantPercent)) return Base.SystemText.Shop_ThisIsAUselessItem;
        return TextId.None;
    }

    bool IsRefused(TextId reason)
    {
        if (reason.IsNone)
            return false;

        Raise(new HoverTextEvent(Resolve<ITextFormatter>().Format(reason)));
        return true;
    }

    AlbionTask<int> AskForQuantity(TextId question, ItemData item, int max) =>
        RaiseQueryA(new ItemQuantityPromptEvent(new StringId(question), item.Icon, item.IconSubId, max, false));

    async AlbionTask OnBuyFromMerchant(InventorySellEvent e)
    {
        var id = new InventorySlotId(e.Id, e.SlotId);
        var slot = GetSlot(id);
        if (e.Id.Type != InventoryType.Merchant || slot == null || slot.Item.Type != AssetType.Item || IsRefused(WhyNotBuy(id)))
            return;

        var shop = _merchant;
        var item = _getItem(slot.Item);
        var buyer = Buyer;
        int price = MerchantPricing.BuyPrice(item.Value, MerchantPercent);
        int stock = slot.Amount == ItemSlot.Unlimited ? AskForUnlimited : slot.Amount;
        int max = Math.Min(GetRoomInBackpack(buyer, item), ServiceRules.Affordable(stock, price, Resolve<IParty>().TotalGold));
        int quantity = stock == 1 ? 1 : await AskForQuantity(Base.SystemText.Shop_BuyHowManyItems, item, max);
        var services = Resolve<IPlaceActionManager>();
        if (quantity <= 0 || !await services.AskAndPay(quantity * price, shop?.BuyText))
            return;

        var target = Resolve<IParty>()[new PartyMemberId(AssetType.PartyMember, buyer.Id)]?.StatusBarUiPosition ?? Vector2.Zero;
        var inventory = _getInventory(buyer);
        var goods = ServiceRules.NewItem(item, quantity);
        foreach (var x in inventory.BackpackSlots.OrderBy(x => x.Item.IsNone)) // Heaps first
        {
            int room = Math.Min(goods.Amount, GetRoom(x, item.Id, item.IsStackable));
            if (room > 0)
                x.TransferFrom(goods, (ushort)room, _getItem);
        }

        if (slot.Amount != ItemSlot.Unlimited)
            Remove(slot, quantity);

        services.OnBought();
        await ShowItemMoving(item.Id, slot.LastUiPosition, target); // Paid and handed over already, only the windows show it afterwards
        Update(e.Id);
        Update(buyer);
        await RaiseA(shop?.BoughtText is { } text
            ? new ShowMessageEvent(Resolve<ITextFormatter>().Format(text))
            : new ShowMessageEvent(Base.SystemText.Shop_TheItemsHaveBeenBought));
    }

    async AlbionTask OnSellToMerchant(InventorySellToMerchantEvent e)
    {
        var id = new InventorySlotId(e.Id, e.SlotId);
        var slot = GetSlot(id);
        if (_merchant is not { OnlySells: false } shop || slot == null || slot.Item.Type != AssetType.Item || IsRefused(WhyNotSell(id)))
            return;

        var item = _getItem(slot.Item);
        var merchant = _getInventory((InventoryId)shop.MerchantId);
        int max = Math.Min(slot.Amount, GetRoomAtMerchant(merchant, item.Id));
        int quantity = slot.Amount == 1 ? 1 : await AskForQuantity(Base.SystemText.Shop_SellHowManyItems, item, max);
        if (quantity <= 0)
            return;

        int total = quantity * MerchantPricing.SellPrice(item.Value, shop.PricePercent);
        const Base.SystemText question = Base.SystemText.Shop_IllGiveYouNNCoinsForThatDoYouWantToSellIt;
        var offer = Resolve<ITextFormatter>().Format(question, total / 10, total % 10);
        if (!await RaiseQueryA(new YesNoPromptEvent(question) { Text = offer }) || !await CanTakeFrom(slot))
            return;

        if (!CanItemBeTaken(slot))
        {
            ShowCannotTakeMessage(slot);
            return;
        }

        var sold = slot.DeepClone();
        Remove(slot, quantity);
        Update(e.Id);
        await ShowItemMoving(item.Id, slot.LastUiPosition, merchant.BackpackSlots[0].LastUiPosition);

        foreach (var x in merchant.BackpackSlots.OrderBy(x => x.Item != item.Id)) // Heaps first
        {
            int room = Math.Min(quantity, GetRoom(x, item.Id, true));
            if (room == 0)
                continue;

            if (x.Item.IsNone)
            {
                x.Item = item.Id;
                x.Amount = 0;
                x.Charges = sold.Charges;
                x.Enchantment = sold.Enchantment;
                x.Flags = sold.Flags;
            }

            x.Amount += (ushort)room;
            quantity -= room;
        }

        Raise(new SharePartyGoldEvent(total));
        Update((InventoryId)shop.MerchantId);
        await RaiseA(new ShowMessageEvent(Base.SystemText.Shop_TheItemsHaveBeenSold));
    }

    static void Remove(ItemSlot slot, int quantity)
    {
        slot.Amount -= (ushort)quantity;
        if (slot.Amount == 0)
            slot.Clear();
    }

    AlbionTask ShowItemMoving(ItemId item, Vector2 from, Vector2 to) =>
        RaiseA(new LinearItemTransitionEvent(
            item,
            (int)from.X,
            (int)from.Y,
            (int)to.X,
            (int)to.Y,
            ReadVar(V.Game.Ui.Transitions.ItemMovementTransitionTimeSeconds)));

    void OnGiveItem(InventoryGiveItemEvent e)
    {
        if (_hand.Item.IsNone)
            return;

        var inventory = _getInventory((InventoryId)e.MemberId);
        PutAway(inventory);
        Update(inventory.Id);
        SetCursor();
    }

    AlbionTask<int> GetQuantity(bool discard, IInventory inventory, ItemSlotId slotId)
    {
        var slot = inventory.GetSlot(slotId);
        if (slot.Amount == 1)
            return AlbionTask.FromResult(1);

        var text = (slot.Item.Type, discard) switch
        {
            (AssetType.Gold, true) => Base.SystemText.Gold_ThrowHowMuchGoldAway,
            (AssetType.Gold, false) => Base.SystemText.Gold_TakeHowMuchGold,
            (AssetType.Rations, true) => Base.SystemText.Gold_ThrowHowManyRationsAway,
            (AssetType.Rations, false) => Base.SystemText.Gold_TakeHowManyRations,
            (AssetType.Item, true) => Base.SystemText.InvMsg_ThrowHowManyItemsAway,
            (AssetType.Item, false) => Base.SystemText.InvMsg_TakeHowManyItems,
            var x => throw new InvalidOperationException($"Unexpected item contents {x}")
        };

        var (sprite, subId, _) = GetSprite(slot.Item);
        var promptEvent = new ItemQuantityPromptEvent(new StringId(text), sprite, subId, slot.Amount, slotId == ItemSlotId.Gold);
        return RaiseQueryA(promptEvent);

        /* if (RaiseAsync(, continuation) == 0)
        {
            ApiUtil.Assert("ItemManager.GetQuantity tried to open a quantity dialog, but no-one was listening for the event.");
            return 0;
        } */
    }

    (SpriteId sprite, int subId, int frameCount) GetSprite(ItemId id)
    {
        switch (id.Type)
        {
            case AssetType.None: return (AssetId.None, 0, 1);
            case AssetType.Gold: return (Base.CoreGfx.UiGold, 0, 1);
            case AssetType.Rations: return (Base.CoreGfx.UiFood, 0, 1);
            case AssetType.Item:
                {
                    var item = _getItem(id);
                    return (item.Icon, item.IconSubId, item.IconAnim);
                }
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(id),
                    id,
                    $"{id} was expected to be None, Gold, Rations or an Item");
        }
    }

    async AlbionTask OnSlotEvent(InventorySlotEvent e)
    {
        var slotId = new InventorySlotId(e.Id, e.SlotId);
        bool redirected = false;

        bool isWorn = _hand.Item.Type == AssetType.Item && e.Id.Type == InventoryType.Player && e.SlotId.IsBodyPart();
        if (isWorn || !DoesSlotAcceptItemInHand(e.Id, e.SlotId))
        {
            slotId = new InventorySlotId(slotId.Id, GetBestSlot(slotId));
            redirected = slotId.Slot != e.SlotId;
            if (slotId.Slot == ItemSlotId.None)
                ShowWhyNotWear(new InventorySlotId(e.Id, e.SlotId));
        }

        if (slotId.Slot is ItemSlotId.None or ItemSlotId.CharacterBody)
            return;

        Inventory inventory = _getInventory(slotId.Id);
        ItemSlot slot = inventory?.GetSlot(slotId.Slot);
        if (slot == null)
            return;

        var cursorManager = Resolve<ICursorManager>();
        var window = Resolve<IGameWindow>();
        var cursorUiPosition = window.PixelToUi(cursorManager.Position);

        var inventoryAction = GetInventoryAction(slotId);
        if (inventoryAction == InventoryAction.Swap && !await CanTakeFrom(slot))
            return;

        if (inventoryAction is InventoryAction.Swap or InventoryAction.PutDown or InventoryAction.Coalesce && !await CanPutInto(slot))
            return;

        switch (inventoryAction)
        {
            case InventoryAction.Pickup:
                {
                    if (!await CanTakeFrom(slot))
                        return;

                    if (slot.Amount == 1)
                    {
                        PickupItem(slot, null);
                    }
                    else if (e is InventoryPickupEvent pickup)
                    {
                        PickupItem(slot, pickup.Amount);
                    }
                    else
                    {
                        var quantity = await GetQuantity(false, inventory, e.SlotId);
                        if (quantity > 0)
                            PickupItem(slot, (ushort)quantity);
                    }
                    break;
                }

            case InventoryAction.PutDown:
            {
                // #61: the off-hand (LeftHand) holds at most ONE ammunition item (the original caps
                // it for ranged weapons); the rest stays in the backpack. Non-ammo transfers in full.
                var heldData = _hand.Item.Type == AssetType.Item ? _getItem(_hand.Item) : null;
                ushort? putQuantity = (slotId.Slot == ItemSlotId.LeftHand && heldData?.TypeId == ItemType.Ammo)
                    ? (ushort)1
                    : null;

                if (!redirected)
                {
                    slot.TransferFrom(_hand, putQuantity, _getItem);
                }
                else
                {
                    var transitionEvent = new LinearItemTransitionEvent(
                        _hand.Item,
                        (int)cursorUiPosition.X,
                        (int)cursorUiPosition.Y,
                        (int)slot.LastUiPosition.X,
                        (int)slot.LastUiPosition.Y,
                        ReadVar(V.Game.Ui.Transitions.ItemMovementTransitionTimeSeconds));

                    // It belongs to its new place at once, the game could be saved during the flight. The window shows it afterwards
                    slot.TransferFrom(_hand, putQuantity, _getItem);
                    ApplyCurseOnEquip(slot);
                    SetCursor();
                    await RaiseA(transitionEvent);
                }

                break;
            }

            case InventoryAction.Swap:
            {
                if (!redirected)
                {
                    SwapItems(slot);
                }
                else
                {
                    // Original game didn't handle this, but doesn't hurt.
                    var transitionEvent1 = new LinearItemTransitionEvent(
                        _hand.Item,
                        (int)cursorUiPosition.X,
                        (int)cursorUiPosition.Y,
                        (int)slot.LastUiPosition.X,
                        (int)slot.LastUiPosition.Y,
                        ReadVar(V.Game.Ui.Transitions.ItemMovementTransitionTimeSeconds));

                    var transitionEvent2 = new LinearItemTransitionEvent(
                        slot.Item,
                        (int)slot.LastUiPosition.X,
                        (int)slot.LastUiPosition.Y,
                        (int)cursorUiPosition.X,
                        (int)cursorUiPosition.Y,
                        ReadVar(V.Game.Ui.Transitions.ItemMovementTransitionTimeSeconds));

                    SwapItems(slot);
                    ApplyCurseOnEquip(slot);
                    var transition1 = RaiseA(transitionEvent1);
                    var transition2 = RaiseA(transitionEvent2);
                    await transition1;
                    await transition2;
                }

                break;
            }

            // Shouldn't be possible for this to be a redirect as redirects only happen between body parts and they don't allow stacks.
            case InventoryAction.Coalesce:
                {
                    if (e is InventoryPickupEvent pickup)
                        PickupItem(slot, pickup.Amount);
                    else
                        CoalesceItems(slot);
                    break;
                }
            case InventoryAction.NoCoalesceFullStack: break; // No-op
        }

        ApplyCurseOnEquip(slot);
        Update(slotId.Id);
        SetCursor();
    }

    // Equipping a cursed item traps it: the template's Cursed flag becomes the per-slot
    // Cursed flag the take-guard (CanItemBeTaken) already checks, so it can't be removed
    // until a Remove-curse service clears it. Previously only save-loaded curses stuck.
    void ApplyCurseOnEquip(ItemSlot slot)
    {
        if (slot == null
            || slot.Id.Id.Type != InventoryType.Player
            || !slot.Id.Slot.IsBodyPart()
            || slot.Item.Type != AssetType.Item)
            return;

        var item = _getItem(slot.Item);
        if (item != null && (item.Flags & ItemFlags.Cursed) != 0 && (slot.Flags & ItemSlotFlags.Cursed) == 0)
        {
            slot.Flags |= ItemSlotFlags.Cursed;
            Info($"[Inv] {slot.Item} is cursed and clings to {slot.Id.Id}!");
        }
    }

    async AlbionTask OnDiscard(InventoryDiscardEvent e)
    {
        var inventory = _getInventory(e.Id);

        // Vital plot items (ItemFlags.PlotItem — the Goddess' amulet, quest keys etc)
        // can never be thrown away: losing one would soft-lock the game.
        var discardSlot = inventory.GetSlot(e.SlotId);
        if (discardSlot?.Item.Type == AssetType.Item)
        {
            var itemData = _getItem(discardSlot.Item);
            if (itemData != null && (itemData.Flags & ItemFlags.PlotItem) != 0)
            {
                var tf = Resolve<ITextFormatter>();
                Raise(new DescriptionTextEvent(tf.Format(Base.SystemText.InvMsg_ThisIsAVitalItem)));
                return;
            }
        }

        var quantity = await GetQuantity(true, inventory, e.SlotId);

        if (quantity <= 0)
        {
            return;
        }

        var slot = inventory.GetSlot(e.SlotId);
        ushort itemsToDrop = Math.Min((ushort)quantity, slot.Amount);

        var prompt = slot.Item.Type switch
        {
            AssetType.Gold => Base.SystemText.Gold_ReallyThrowTheGoldAway,
            AssetType.Rations => Base.SystemText.Gold_ReallyThrowTheRationsAway,
            AssetType.Item when itemsToDrop == 1 => Base.SystemText.InvMsg_ReallyThrowThisItemAway,
            _ => Base.SystemText.InvMsg_ReallyThrowTheseItemsAway,
        };

        var response = await RaiseQueryA(new YesNoPromptEvent(prompt));

        if (!response || !await CanTakeFrom(slot))
            return;

        if (!slot.Item.IsNone)
        {
            var maxTransitions = ReadVar(V.Game.Ui.Transitions.MaxDiscardTransitions);
            var transitionsToShow = Math.Min(itemsToDrop, maxTransitions);

            for (int i = 0; i < transitionsToShow; i++)
                _ = RaiseA(new GravityItemTransitionEvent(slot.Item, e.NormX, e.NormY));
        }

        slot.Amount -= itemsToDrop;
        Update(e.Id);
        SetCursor();
    }

    void SetCursor()
    {
        var (sprite, subId, frameCount) = GetSprite(_hand.Item);
        Raise(new SetCursorEvent(_hand.Item.IsNone ? Base.CoreGfx.Cursor : Base.CoreGfx.CursorSmall));
        Raise(new SetHeldItemCursorEvent(sprite, subId, frameCount, _hand.Amount, _hand.Item == AssetId.Gold, (_hand.Flags & ItemSlotFlags.Broken) != 0));
    }

    void CoalesceItems(ItemSlot slot)
    {
        ApiUtil.Assert(slot.CanCoalesce(_hand, _getItem));
        ApiUtil.Assert(slot.Amount < ItemSlot.MaxItemCount || slot.Item.Type is AssetType.Gold or AssetType.Rations);
        slot.TransferFrom(_hand, null, _getItem);
    }

    void SwapItems(ItemSlot slot)
    {
        // Check if the item can be taken
        if (!CanItemBeTaken(slot))
        {
            ShowCannotTakeMessage(slot);
            return;
        }

        _hand.Swap(slot);
        _handSource = slot.Id;
    }

    // void RaiseStatusMessage(TextId textId) => Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format(textId)));

    public int GetItemCount(InventoryId id, ItemId item) => _getInventory(id).EnumerateAll().Where(x => x.Item == item).Sum(x => (int?)x.Amount) ?? 0;
    public bool IsBackpackFull(InventoryId id) => _getInventory(id)?.BackpackSlots.All(x => !x.Item.IsNone) == true;

    public ushort TryGiveItems(InventoryId id, ItemSlot donor, ushort? amount, bool canBeTooHeavy = true)
    {
        ArgumentNullException.ThrowIfNull(donor);

        ushort totalTransferred = 0;
        ushort remaining = amount ?? ushort.MaxValue;

        if (id.Type == InventoryType.Player && donor.Item.Type == AssetType.Item && !canBeTooHeavy
            && TryResolve<IParty>()?.StatusBarOrder.FirstOrDefault(x => x.Id.Id == id.Id)?.Effective is { } sheet
            && _getItem(donor.Item) is { Weight: > 0 } item)
        {
            int fit = Math.Max(0, sheet.MaxWeight - 1 - sheet.TotalWeight) / item.Weight; // At the limit nobody can walk
            remaining = (ushort)Math.Min(remaining, fit);
            if (remaining == 0)
                return 0;
        }

        var inventory = _getInventory(id);

        if (donor.Item == AssetId.Gold)
            return inventory.Gold.TransferFrom(donor, remaining, _getItem);

        if (donor.Item == AssetId.Rations)
            return inventory.Rations.TransferFrom(donor, remaining, _getItem);

        for (int i = 0; i < (int)ItemSlotId.NormalSlotCount && amount != 0; i++)
        {
            if (!inventory.Slots[i].CanCoalesce(donor, _getItem))
                continue;

            ushort transferred = inventory.Slots[i].TransferFrom(donor, remaining, _getItem);
            remaining -= transferred;
            totalTransferred += transferred;
            if (remaining == 0 || donor.Item.IsNone)
                break;
        }

        return totalTransferred;
    }

    public ushort TryTakeItems(InventoryId id, ItemSlot acceptor, ItemId item, ushort? amount)
    {
        // A null acceptor means "remove / destroy" rather than transfer to a slot — the
        // items are absorbed into a throwaway scratch slot and discarded. Used by the
        // ChangeItem subtract map-event path (SheetApplier.ApplyItem), which has no
        // destination slot. Without this the subtract path would throw. The scratch is
        // cleared between transfers so it never caps at MaxItemCount on large removals.
        bool destroy = acceptor == null;
        acceptor ??= new ItemSlot(new InventorySlotId(InventoryType.Temporary, 0, ItemSlotId.None));

        ushort totalTransferred = 0;
        ushort remaining = amount ?? ushort.MaxValue;
        var inventory = _getInventory(id);

        if (item == AssetId.Gold)
            return acceptor.TransferFrom(inventory.Gold, remaining, _getItem);

        if (item == AssetId.Rations)
            return acceptor.TransferFrom(inventory.Rations, remaining, _getItem);

        // Things that disappear can also be taken off the body
        if (destroy && inventory != null)
        {
            foreach (var slot in inventory.EnumerateBodyParts())
            {
                if (remaining == 0)
                    break;

                if (slot == null || slot.Item != item)
                    continue;

                acceptor.Clear();
                ushort transferred = acceptor.TransferFrom(slot, remaining, _getItem);
                totalTransferred += transferred;
                remaining -= transferred;
            }
        }

        for (int i = 0; i < (int)ItemSlotId.NormalSlotCount && remaining != 0; i++)
        {
            if (inventory.Slots[i].Item != item)
                continue;

            if (destroy) acceptor.Clear();
            ushort transferred = acceptor.TransferFrom(inventory.Slots[i], remaining, _getItem);
            totalTransferred += transferred;
            remaining -= transferred;
            if (remaining == 0)
                break;
        }

        return totalTransferred;
    }

    // Clock, compass and monster eye are shown from then on. The thing itself is used up by that (PUM_Activate_inventory_item)
    static readonly (ItemId Item, ActiveItems Flag, TextId Text)[] SpecialItems =
    [
        (Base.Item.Compass, ActiveItems.Compass, Base.SystemText.SpecialItem_TheCompassHasBeenActivated),
        (Base.Item.MonsterEye, ActiveItems.MonsterEye, Base.SystemText.SpecialItem_TheMonsterEyeHasBeenActivated),
        (Base.Item.Clock, ActiveItems.Clock, Base.SystemText.SpecialItem_TheClockHasBeenActivated),
    ];

    public TextId WhyNotActivateSpecial(InventorySlotId id)
    {
        var slot = _getInventory(id.Id).GetSlot(id.Slot);
        if (IsFighting)
            return Base.SystemText.InvPopup_NotDuringCombat;
        if ((slot.Flags & ItemSlotFlags.Broken) != 0)
            return Base.SystemText.InvMsg_ItemIsBroken;

        var active = TryResolve<IGameState>()?.ActiveItems ?? 0;
        return SpecialItems.Any(x => x.Item == slot.Item && (active & x.Flag) != 0) ? Base.SystemText.InvMsg_ThisItemIsAlreadyActivated : TextId.None;
    }

    public TextId WhyNotUse(InventorySlotId id)
    {
        var slot = _getInventory(id.Id).GetSlot(id.Slot);
        if (IsFighting && _getItem(slot.Item)?.TypeId != ItemType.Drink)
            return Base.SystemText.InvPopup_NotDuringCombat;
        return (slot.Flags & ItemSlotFlags.Broken) != 0 ? Base.SystemText.InvMsg_ItemIsBroken : TextId.None;
    }

    bool IsFighting => TryResolve<UAlbion.Game.Combat.ICombatManager>()?.IsFighting == true;

    void OnActivateItem(ActivateItemEvent e)
    {
        var slot = _getInventory(e.SlotId.Id).GetSlot(e.SlotId.Slot);
        var (item, _, text) = SpecialItems.FirstOrDefault(x => x.Item == slot.Item);
        if (item.IsNone || !WhyNotActivateSpecial(e.SlotId).IsNone)
            return;

        if (--slot.Amount == 0)
            slot.Clear();

        Raise(new SetSpecialItemActiveEvent(item, true));
        Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format(text)));
        Update(e.SlotId.Id);
    }

    /// <summary>Why somebody can't use the magic of a thing outside of a fight, or None if he can</summary>
    public TextId WhyNotActivate(InventorySlotId id)
    {
        var slot = _getInventory(id.Id).GetSlot(id.Slot);
        var item = _getItem(slot.Item);
        if ((slot.Flags & ItemSlotFlags.Broken) != 0)
            return Base.SystemText.InvMsg_ItemIsBroken;
        if (slot.Charges == 0)
            return Base.SystemText.InvMsg_HasNoChargesLeft;

        var place = Magic.FieldMagic.PlaceOf(TryResolve<IMapManager>()?.Current?.MapData);
        return Assets.LoadSpell(item.Spell) is { } spell && (spell.Environments & place) != 0 ? TextId.None : Base.SystemText.InvMsg_WrongSpellArea;
    }

    void OnActivateItemSpell(ActivateItemSpellEvent e)
    {
        var slot = _getInventory(e.SlotId.Id).GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item || e.SlotId.Id.Type != InventoryType.Player || _getItem(slot.Item).Spell.IsNone)
            return;

        var refusal = WhyNotActivate(e.SlotId);
        if (refusal.IsNone)
            Raise(new Magic.CastPartyItemSpellEvent(new PartyMemberId(AssetType.PartyMember, e.SlotId.Id.Id), e.SlotId));
        else
            Raise(new HoverTextEvent(Resolve<ITextFormatter>().Format(refusal)));
    }

    void OnConsumeSlotCharge(ConsumeItemSlotChargeEvent e)
    {
        var slot = _getInventory(e.SlotId.Id)?.GetSlot(e.SlotId.Slot);
        if (slot?.Item.Type != AssetType.Item)
            return;

        UseUpCharge(slot);
        Update(e.SlotId.Id);
    }

    const byte Endless = 255;

    /// <summary>Of things that come in heaps one is gone. Others lose a charge, and some of them disappear with the last one.</summary>
    void UseUpCharge(ItemSlot slot)
    {
        var item = _getItem(slot.Item);
        Info($"[Inv] The magic of {slot.Item} was used");
        if (item.IsStackable)
        {
            if (--slot.Amount == 0)
                slot.Clear();
            return;
        }

        if (slot.Charges is not (0 or Endless))
            slot.Charges--;
        if (slot.Charges == 0 && (item.Flags & ItemFlags.Unk4) != 0)
            slot.Clear();
    }

    async AlbionTask OnDrinkItem(DrinkItemEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv.GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item)
            return;

        var item = _getItem(slot.Item);
        if (item.TypeId != ItemType.Drink || !WhyNotUse(e.SlotId).IsNone)
            return;

        // Whoever falls in a fight is out of it until its end, so nothing is wasted on him (Healable_member_evaluator)
        var refusals = IsFighting
            ? Resolve<IParty>().StatusBarOrder
                .Where(x => (x.Effective.Combat.Conditions & PlayerConditions.Unconscious) != 0)
                .ToDictionary(x => x.Id, _ => (TextId)Base.SystemText.Misc_IsTooHurtToBeHealed)
            : [];
        var result = await RaiseQueryA(new PartyMemberPromptEvent(Base.SystemText.InvMsg_WhoShouldDrinkThis) { Refusals = refusals });

        if (result == PartyMemberId.None)
            return;

        await RaiseA(new SetContextEvent(ContextType.Subject, result));
        await TriggerItemChain(slot.Item, result);

        slot.Amount--;
        Update(e.SlotId.Id);
    }

    // A shot, or a weapon that was thrown: taken from the backpack as long as there are any
    void OnUseUpItem(UseUpItemEvent e)
    {
        var id = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var inventory = _getInventory(id);
        if (inventory == null)
            return;

        UAlbion.Game.Combat.CombatEquipment.UseUp(inventory, e.SlotId);
        Update(id);
    }

    // Something broke in a fight. The battle puts it with the loot, so here it only disappears.
    void OnBreakSlot(BreakInventorySlotEvent e)
    {
        var id = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var slot = _getInventory(id)?.GetSlot(e.SlotId);
        if (slot == null || slot.Item.IsNone)
            return;

        UAlbion.Game.Combat.CombatEquipment.TakeOne(slot);
        Update(id);
    }

    void OnRepairSlot(RepairInventorySlotEvent e)
    {
        // RepairItem NPC service (RE batch 4): clears the Broken flag, item unchanged.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var slot = _getInventory(invId)?.GetSlot(e.SlotId);
        if (slot == null || slot.Item.Type != AssetType.Item || (slot.Flags & ItemSlotFlags.Broken) == 0)
            return;
        slot.Flags &= ~ItemSlotFlags.Broken;
        Info($"[Inv] Repaired {slot.Item} in {e.MemberId}'s {e.SlotId} slot");
        Raise(new InventoryChangedEvent(invId));
    }

    void OnIdentifySlot(IdentifyInventorySlotEvent e)
    {
        // AskOpinion NPC service (RE batch 4): sets the ExtraInfo (identified) flag.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var slot = _getInventory(invId)?.GetSlot(e.SlotId);
        if (slot == null || slot.Item.Type != AssetType.Item || (slot.Flags & ItemSlotFlags.ExtraInfo) != 0)
            return;
        slot.Flags |= ItemSlotFlags.ExtraInfo;
        Info($"[Inv] Identified {slot.Item} in {e.MemberId}'s {e.SlotId} slot");
        Raise(new InventoryChangedEvent(invId));
    }

    void OnRechargeSlot(RechargeInventorySlotEvent e)
    {
        // RestoreItemEnergy NPC service (RE batch 4): adds charges (capped at the item's
        // MaxCharges) and bumps the enchant counter once per service, capped by
        // MaxEnchantmentCount.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var slot = _getInventory(invId)?.GetSlot(e.SlotId);
        if (slot == null || slot.Item.Type != AssetType.Item || e.Charges == 0)
            return;
        var item = _getItem(slot.Item);
        if (item == null || item.MaxCharges == 0)
            return;

        slot.Charges = (byte)Math.Min(item.MaxCharges, slot.Charges + e.Charges);
        if (slot.Enchantment < item.MaxEnchantmentCount)
            slot.Enchantment++;
        Info($"[Inv] Recharged {slot.Item} to {slot.Charges}/{item.MaxCharges} charges (enchant {slot.Enchantment}/{item.MaxEnchantmentCount})");
        Raise(new InventoryChangedEvent(invId));
    }

    // Even curses don't hold here. What doesn't fit into the backpack stays where it is.
    void OnTakeOffEverything(TakeOffEverythingEvent e)
    {
        var inventory = _getInventory(new InventoryId(e.MemberId));
        foreach (var slot in inventory.EnumerateBodyParts())
        {
            var free = inventory.BackpackSlots.FirstOrDefault(x => x.Item.IsNone);
            if (free != null && !slot.Item.IsNone)
                free.TransferFrom(slot, null, _getItem);
        }

        Update(inventory.Id);
    }

    void OnDestroyCursed(DestroyCursedEquipmentEvent e)
    {
        // RemoveCurse NPC service (RE batch 4): cursed EQUIPPED items are DESTROYED,
        // not uncursed — the service frees the body slots.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var inv = _getInventory(invId);
        if (inv == null)
            return;

        bool any = false;
        foreach (var slot in inv.EnumerateBodyParts())
        {
            if (slot == null || slot.Item.Type != AssetType.Item || (slot.Flags & ItemSlotFlags.Cursed) == 0)
                continue;
            Info($"[Inv] Curse removal destroyed {slot.Item} ({e.MemberId}'s {slot.Id.Slot} slot)");
            slot.Clear();
            any = true;
        }

        if (any)
            Raise(new InventoryChangedEvent(invId));
    }

    AlbionTask OnReadItem(ReadItemEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv.GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item)
            return AlbionTask.CompletedTask;

        var item = _getItem(slot.Item);
        if (item.TypeId != ItemType.Document || !WhyNotUse(e.SlotId).IsNone)
            return AlbionTask.CompletedTask;

        return TriggerItemChain(item.Id);
    }

    // The generic "Use" verb: run the item's UseItem chain (torches, tools, quest items).
    // The menu only offers Use when a chain exists, so this is never a silent dead click.
    AlbionTask OnUseItem(UseItemEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv.GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item || !WhyNotUse(e.SlotId).IsNone)
            return AlbionTask.CompletedTask;

        var item = _getItem(slot.Item);
        PartyMemberId? user = e.SlotId.Id.Type == InventoryType.Player ? new PartyMemberId(AssetType.PartyMember, e.SlotId.Id.Id) : null;
        return item == null ? AlbionTask.CompletedTask : TriggerItemChain(item.Id, user);
    }

    /// <summary>True when the InventoryItems event set has a UseItem chain for the item —
    /// gates the context menu's "Use" verb.</summary>
    public bool HasUseChain(ItemId itemId)
    {
        var item = _getItem(itemId);
        return item != null
            && new EventAction(ActionType.UseItem, (byte)item.TypeId, itemId)
                .FindChain(Assets.LoadEventSet(Base.EventSet.InventoryItems), null) != null;
    }

    async AlbionTask OnReadSpellScroll(ReadSpellScrollEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv.GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item)
            return;

        var item = _getItem(slot.Item);
        if (item.TypeId != ItemType.SpellScroll || !WhyNotUse(e.SlotId).IsNone)
            return;

        var spell = Assets.LoadSpell(item.Spell);
        if (spell == null)
            return;

        // As in the original the last one who knows the school. There is never more than one in the game.
        var target = Resolve<IParty>().StatusBarOrder.LastOrDefault(x =>
            (x.Effective.Combat.Conditions & PlayerConditions.Unconscious) == 0
            && (x.Effective.Magic.SpellClasses & spell.Class.ToFlag()) != 0);

        if (target == null)
        {
            await RaiseA(new ShowMessageEvent(Base.SystemText.InvMsg_NoOneKnowsThisSpellClass));
            return;
        }

        if (target.Effective.Magic.KnownSpells.Contains(spell.Id))
        {
            await RaiseA(new ShowMessageEvent(Base.SystemText.InvMsg_ThisSpellIsAlreadyKnown));
            return;
        }

        if (target.Effective.Level < spell.LevelRequirement)
        {
            await RaiseA(new ShowMessageEvent(Base.SystemText.InvMsg_ThisSpellsLevelIsTooHigh));
            return;
        }

        // INV-02: teach the spell to the validated learner (target), not the scroll's holder.
        Raise(new SetContextEvent(ContextType.Subject, target.Id));
        Raise(new LearnSpellEvent(target.Id.ToSheet(), item.Spell));

        // The original forgets to take the scroll away, so it could be sold again
        if (!ReadVar(V.User.Debug.OriginalFaults))
        {
            Remove(slot, 1);
            Update(e.SlotId.Id);
        }

        await RaiseA(new ShowMessageEvent(Base.SystemText.InvMsg_XLearnedTheSpell));
    }

    AlbionTask TriggerItemChain(ItemId itemId, PartyMemberId? user = null)
        => Resolve<IEventActionManager>().Perform(
            new EventAction(ActionType.UseItem, (byte)(_getItem(itemId)?.TypeId ?? 0), itemId)
            {
                Actor = ActionActor.PartyMember,
                ActorId = user ?? Resolve<IParty>().Leader.Id
            }).AsUntyped;
}
