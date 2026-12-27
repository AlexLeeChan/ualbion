using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Input;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Inventory;

public class LogicalInventorySlot : UiElement
{
    readonly InventorySlotId _id;
    readonly VisualInventorySlot _visual;
    int _version = 1;

    /// <summary>The owner has left the party or was beaten. Nobody can use his things before they are taken. Those that nobody may leave here have a blue frame.</summary>
    public bool IsLeftBehind { get => _visual.ShowsVitalThings; init => _visual.ShowsVitalThings = value; }
    /// <summary>Things that lie around. Nobody can put anything back</summary>
    public bool IsJunkPile { get; init; }
    internal bool IsRefusingItems => IsJunkPile && !Resolve<IInventoryManager>().ItemInHand.Item.IsNone;

    public LogicalInventorySlot(InventorySlotId id)
    {
        On<InventoryChangedEvent>(e =>
        {
            if (e.Id == _id.Id)
                _version++;
        });

        _id = id;

        IText amountSource;
        if (id.Slot == ItemSlotId.Gold)
        {
            amountSource = new DynamicText(() =>
            {
                var gold = Inventory?.Gold.Amount ?? 0;
                return [new TextBlock($"{gold / 10}.{gold % 10}")]; // todo: i18n: May need to vary based on the current game language
            }, _ => _version);
        }
        else if (id.Slot == ItemSlotId.Rations)
        {
            amountSource = new DynamicText(() =>
            {
                var food = Inventory?.Rations.Amount ?? 0;
                return [new TextBlock(food.ToString())]; // todo: i18n: Will need to be changed if we support a language that doesn't use Hindu-Arabic numerals.
            }, _ => _version);
        }
        else
        {
            amountSource = new DynamicText(() =>
            {
                var slotInfo = Slot;
                return slotInfo == null || slotInfo.Amount < 2
                    ? []
                    : new[] { new TextBlock(slotInfo.Amount == ItemSlot.Unlimited ? "**" : slotInfo.Amount.ToString()) { Alignment = TextAlignment.Right } }; // todo: i18n: Will need to be changed if we support a language that doesn't use Hindu-Arabic numerals.
            }, _ => _version);
        }

        _visual = AttachChild(new VisualInventorySlot(_id, amountSource, () => Slot))
            .OnButtonDown(() =>
            {
                var im = Resolve<IInventoryManager>();
                var inputBinder = Resolve<IInputBinder>();
                if (!im.ItemInHand.Item.IsNone
                    || inputBinder.IsCtrlPressed
                    || inputBinder.IsShiftPressed
                    || inputBinder.IsAltPressed)
                {
                    _visual!.SuppressNextDoubleClick = true;
                }
            })
            .OnClick(() =>
            {
                if (IsRefusingItems)
                    return;

                var inputBinder = Resolve<IInputBinder>();
                if (inputBinder.IsCtrlPressed)
                    Raise(new InventoryPickupEvent(null, _id.Id, _id.Slot));
                else if (inputBinder.IsShiftPressed)
                    Raise(new InventoryPickupEvent(5, _id.Id, _id.Slot));
                else if (inputBinder.IsAltPressed)
                    Raise(new InventoryPickupEvent(1, _id.Id, _id.Slot));
                else
                    Raise(new InventorySwapEvent(_id.Id, _id.Slot));
            })
            .OnDoubleClick(() =>
            {
                if (!IsRefusingItems)
                    Raise(new InventoryPickupEvent(null, _id.Id, _id.Slot));
            })
            .OnRightClick(OnRightClick)
            .OnHover(Hover)
            .OnBlur(Blur);
    }

    public override string ToString() => $"InventorySlot:{_id}";
    IInventory Inventory => Resolve<IGameState>().GetInventory(_id.Id);
    IReadOnlyItemSlot Slot => Inventory?.GetSlot(_id.Slot);

    void Blur()
    {
        var inventoryManager = Resolve<IInventoryManager>();
        var hand = inventoryManager.ItemInHand;
        Raise(new SetCursorEvent(hand.Item.IsNone ? Base.CoreGfx.Cursor : Base.CoreGfx.CursorSmall));
        Raise(new HoverTextEvent(null));
    }

    void Hover()
    {
        var inventoryManager = Resolve<IInventoryManager>();
        var inventory = Resolve<IGameState>().GetInventory(_id.Id);
        var tf = Resolve<ITextFormatter>();

        if (IsRefusingItems)
        {
            Raise(new HoverTextEvent(tf.Format(Base.SystemText.Chest_YouCantPutItBack)));
            _visual.Hoverable = false;
            return;
        }

        var slotInfo = Slot;
        string itemName = null;
        if (slotInfo?.Item.Type == AssetType.Item)
        {
            var item = Assets.LoadItem(slotInfo.Item);
            itemName = Assets.LoadStringSafe(item.Name);

            if (_id.Id.Type == InventoryType.Merchant)
            {
                int price = MerchantPricing.BuyPrice(item.Value, inventoryManager.ActiveMerchant?.PricePercent ?? MerchantPricing.DefaultPercent);
                var text = price > Resolve<IParty>().TotalGold ? Base.SystemText.Item_X_NGold : Base.SystemText.Item_X_NGold2;
                Raise(new HoverTextEvent(tf.Format(text, itemName, price / 10, price % 10)));
                Raise(new SetCursorEvent(Base.CoreGfx.CursorSelected));
                _visual.Hoverable = true;
                return;
            }
        }

        var hand = inventoryManager.ItemInHand;
        string itemInHandName = null;
        if (hand.Item.Type == AssetType.Item)
        {
            var itemInHand = Assets.LoadItem(hand.Item);
            itemInHandName = Assets.LoadStringSafe(itemInHand.Name);
        }

        var action = inventoryManager.GetInventoryAction(_id);
        _visual.Hoverable = true;
        switch (action)
        {
            case InventoryAction.Nothing:
                _visual.Hoverable = false;
                break;
            case InventoryAction.Pickup: // <Item name>
            {
                if (itemName != null)
                {
                    Raise(new HoverTextEvent(tf.Format(Base.SystemText.Item_X, itemName)));
                    Raise(new SetCursorEvent(Base.CoreGfx.CursorSelected));
                }
                else if(_id.Slot is ItemSlotId.Gold or ItemSlotId.Rations)
                {
                    bool isGold = _id.Slot == ItemSlotId.Gold;
                    int amount = isGold ? inventory.Gold.Amount : inventory.Rations.Amount;
                    var text = isGold
                        ? tf.Format(Base.SystemText.Gold_NNGold, amount / 10, amount % 10)
                        : tf.Format(Base.SystemText.Gold_NRations, amount);
                    Raise(new HoverTextEvent(text));
                    Raise(new SetCursorEvent(Base.CoreGfx.CursorSelected));
                }
                break;
            }
            case InventoryAction.PutDown: // Put down %s
            {
                if (itemInHandName != null)
                {
                    var text = tf.Format(Base.SystemText.Item_PutDownX, itemInHandName);
                    Raise(new HoverTextEvent(text));
                }
                break;
            }
            case InventoryAction.Swap: // Swap %s with %s
            {
                if (itemInHandName != null && itemName != null)
                {
                    var text = tf.Format(Base.SystemText.Item_SwapXWithX, itemInHandName, itemName);
                    Raise(new HoverTextEvent(text));
                }
                break;
            }
            case InventoryAction.Coalesce: // Add
            {
                Raise(new HoverTextEvent(tf.Format(Base.SystemText.Item_Add)));
                break;
            }
            case InventoryAction.NoCoalesceFullStack: // {YELLOW}This space is occupied!
            {
                Raise(new HoverTextEvent(tf.Format(Base.SystemText.Item_ThisSpaceIsOccupied)));
                break;
            }
        }
    }

    void OnRightClick()
    {
        if (Resolve<IInventoryManager>().PutItemInHandBack())
            return;

        var inventory = Resolve<IGameState>().GetInventory(_id.Id);
        var slotInfo = inventory.GetSlot(_id.Slot);
        if (slotInfo?.Item.Type != AssetType.Item)
        {
            OnRightClickSpecial(slotInfo);
            return;
        }

        var tf = Resolve<ITextFormatter>();
        var window = Resolve<IGameWindow>();
        var cursorManager = Resolve<ICursorManager>();

        var item = Assets.LoadItem(slotInfo.Item);
        var itemPosition = window.UiToNorm(slotInfo.LastUiPosition);
        var heading = tf.Center().NoWrap().Fat().Format(item.Name);

        IText S(TextId textId, bool disabled = false)
            => tf
                .Center()
                .NoWrap()
                .Ink(disabled ? Base.Ink.Yellow : Base.Ink.White)
                .Format(textId);

        // Drop (Yellow inactive when critical)
        // Examine
        // Use (e.g. torch)
        // Drink
        // Activate (compass, clock, monster eye)
        // Activate spell (if has spell, yellow if combat spell & not in combat etc)
        // Read (e.g. metal-magic knowledge, maps)

        var inventoryManager = Resolve<IInventoryManager>();
        bool isPlotItem = (item.Flags & ItemFlags.PlotItem) != 0;
        var options = new List<ContextMenuOption>();

        if (_id.Id.Type == InventoryType.Merchant)
        {
            var refusal = inventoryManager.WhyNotBuy(_id);
            options.Add(new ContextMenuOption(
                S(Base.SystemText.Shop_Buy, !refusal.IsNone),
                refusal.IsNone ? new InventorySellEvent(_id.Id, _id.Slot) : new HoverTextEvent(tf.Format(refusal)),
                ContextMenuGroup.Actions,
                !refusal.IsNone));
        }
        else
        {
            options.Add(
                new ContextMenuOption(
                    S(Base.SystemText.InvPopup_Drop, isPlotItem),
                    isPlotItem
                        ? new HoverTextEvent(
                            tf.Format(
                                Base.SystemText.InvMsg_ThisIsAVitalItem))
                        : new InventoryDiscardEvent(itemPosition.X, itemPosition.Y, _id.Id, _id.Slot),
                    ContextMenuGroup.Actions,
                    isPlotItem));
        }

        options.Add(new ContextMenuOption(
            S(Base.SystemText.InvPopup_Examine),
            new InventoryExamineEvent(item.Id) { Slot = slotInfo },
            ContextMenuGroup.Actions));

        if (IsLeftBehind)
        {
            Raise(new ContextMenuEvent(window.PixelToUi(cursorManager.Position), heading, options));
            return;
        }

        var whyNot = inventoryManager.WhyNotUse(_id);
        ContextMenuOption Option(TextId name, IEvent e) => new(
            S(name, !whyNot.IsNone),
            whyNot.IsNone ? e : new HoverTextEvent(tf.Format(whyNot)),
            ContextMenuGroup.Actions,
            !whyNot.IsNone);

        if (item.TypeId == ItemType.Document && _id.Id.Type == InventoryType.Player)
        {
            options.Add(Option(Base.SystemText.InvPopup_Read, new ReadItemEvent(_id)));
        }

        if (item.TypeId == ItemType.SpellScroll && _id.Id.Type == InventoryType.Player && TryResolve<Game.Combat.ICombatManager>()?.IsFighting != true)
        {
            options.Add(Option(Base.SystemText.InvPopup_LearnSpell, new ReadSpellScrollEvent(_id)));
        }

        if (item.TypeId == ItemType.Drink && _id.Id.Type == InventoryType.Player)
        {
            options.Add(Option(Base.SystemText.InvPopup_Drink, new DrinkItemEvent(_id)));
        }

        // The generic "Use" verb (torches, tools, quest items): offered when the item has a
        // UseItem chain in the InventoryItems event set. Documents/scrolls/drinks keep their
        // specialised verbs; anything chain-driven gets Use like the original.
        if (_id.Id.Type == InventoryType.Player
            && item.TypeId is not (ItemType.Document or ItemType.SpellScroll or ItemType.Drink)
            && (TryResolve<IInventoryManager>()?.HasUseChain(item.Id) ?? false))
        {
            options.Add(Option(Base.SystemText.InvPopup_Use, new UseItemEvent(_id)));
        }

        if (item.TypeId == ItemType.HeadsUpDisplayItem && _id.Id.Type == InventoryType.Player)
        {
            var refusal = inventoryManager.WhyNotActivateSpecial(_id);
            options.Add(new ContextMenuOption(
                S(Base.SystemText.InvPopup_Activate, !refusal.IsNone),
                refusal.IsNone ? new ActivateItemEvent(_id) : new HoverTextEvent(tf.Format(refusal)),
                ContextMenuGroup.Actions,
                !refusal.IsNone));
        }

        // In a fight it is an order
        if (!item.Spell.IsNone && _id.Id.Type == InventoryType.Player && TryResolve<Game.Combat.ICombatManager>()?.IsFighting != true)
        {
            var refusal = inventoryManager.WhyNotActivate(_id);
            options.Add(new ContextMenuOption(
                S(Base.SystemText.InvPopup_ActivateSpell, !refusal.IsNone),
                refusal.IsNone ? new ActivateItemSpellEvent(_id) : new HoverTextEvent(tf.Format(refusal)),
                ContextMenuGroup.Actions,
                !refusal.IsNone));
        }

        if (inventoryManager.ActiveMerchant is { OnlySells: false } && _id.Id.Type == InventoryType.Player)
        {
            var refusal = inventoryManager.WhyNotSell(_id);
            options.Add(new ContextMenuOption(
                S(Base.SystemText.InvPopup_Sell, !refusal.IsNone),
                refusal.IsNone ? new InventorySellToMerchantEvent(_id.Id, _id.Slot) : new HoverTextEvent(tf.Format(refusal)),
                ContextMenuGroup.Actions,
                !refusal.IsNone));
        }

        var uiPosition = window.PixelToUi(cursorManager.Position);
        Raise(new ContextMenuEvent(uiPosition, heading, options));
    }

    void OnRightClickSpecial(IReadOnlyItemSlot slotInfo)
    {
        if (slotInfo.Item.IsNone)
            return;

        var tf = Resolve<ITextFormatter>();
        var window = Resolve<IGameWindow>();
        var cursorManager = Resolve<ICursorManager>();
        var headingText = slotInfo.Item == AssetId.Gold
            ? Base.SystemText.Gold_Gold 
            : Base.SystemText.Gold_Rations;

        var itemPosition = window.UiToNorm(slotInfo.LastUiPosition);
        var heading = tf.Center().NoWrap().Fat().Format(headingText);

        IText S(TextId textId) => tf.Center().NoWrap().Ink(Base.Ink.White).Format(textId);
        var options = new List<ContextMenuOption>
        {
            new(S( Base.SystemText.Gold_ThrowAway),
                new InventoryDiscardEvent(itemPosition.X, itemPosition.Y, _id.Id, _id.Slot),
                ContextMenuGroup.Actions)
        };

        var uiPosition = window.PixelToUi(cursorManager.Position);
        Raise(new ContextMenuEvent(uiPosition, heading, options));
    }
}

