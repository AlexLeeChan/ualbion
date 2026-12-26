using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Events.Transitions;
using UAlbion.Game.State.Player;

namespace UAlbion.Game.State;

public class PartyInventory : Component
{
    readonly Func<InventoryId, Inventory> _getInventory;

    public PartyInventory(Func<InventoryId, Inventory> getInventory)
    {
        _getInventory = getInventory;
        On<InventoryTakeAllEvent>(TakeAll);
        On<SharePartyGoldEvent>(e => Share(x => x.Gold, e.Amount));
        On<SharePartyFoodEvent>(e => Share(x => x.Rations, e.Amount, true));
        On<ModifyGoldEvent>(e => ChangeShared(x => x.Gold, e.Operation, e.Amount));
        On<ModifyRationsEvent>(e => ChangeShared(x => x.Rations, e.Operation, e.Amount, true));
        // SCRIPT-01: honour the NumericOperation (Subtract must REMOVE, SetToMinimum clears) like
        // the sibling ChangeItemEvent — the old GiveToParty ignored it and always added.
        OnAsync<ModifyItemCountEvent>(e =>
        {
            ChangePartyItemAmount(e.ItemId, e.Operation, e.Amount, true);
            return TryResolve<IGiftManager>()?.Tell() ?? AlbionTask.CompletedTask;
        });
        // INV-01: ChangeItemEvent is handled by GameState -> SheetApplier.ApplyItem (target-aware,
        // the faithful path that honours the event's TargetId incl. Everyone). A second handler
        // here applied it party-wide as well, doubling every change_item. Removed to apply once.

        OnAsync<SimpleChestEvent>(e =>
        {
            ItemId itemId = e.ChestType switch
            {
                SimpleChestItemType.Item => e.ItemId,
                SimpleChestItemType.Gold => AssetId.Gold,
                SimpleChestItemType.Rations => AssetId.Rations,
                _ => throw new System.ComponentModel.InvalidEnumArgumentException(nameof(e.ChestType), (int)e.ChestType, typeof(SimpleChestItemType))
            };

            // Money and food are shared by everybody
            if (e.ChestType != SimpleChestItemType.Item)
            {
                ChangeShared(e.ChestType == SimpleChestItemType.Gold ? x => x.Gold : x => x.Rations, NumericOperation.AddAmount, e.Amount, e.ChestType == SimpleChestItemType.Rations);
                MapItemTransition(itemId, Resolve<IParty>().Leader.Id);
                return AlbionTask.CompletedTask;
            }

            // What nobody has room for stays on the map, if the chain asks whether somebody took it. Nine chains don't, there it would be gone
            bool isLost = Context is EventContext { Node: { } node } && node.Next?.Event is not QueryPreviousActionResultEvent;
            var recipient = ChangePartyItemAmount(itemId, NumericOperation.AddAmount, e.Amount, isLost);
            if (recipient.HasValue)
                MapItemTransition(itemId, recipient.Value);
            return TryResolve<IGiftManager>()?.Tell() ?? AlbionTask.CompletedTask;
        });
    }

    void TakeAll(InventoryTakeAllEvent e)
    {
        var party = Resolve<IParty>();
        var inventoryManager = Resolve<IInventoryManager>();
        var chest = _getInventory(e.Source);
        if (chest == null)
            return;

        foreach (var slot in chest.EnumerateAll())
        {
            if (slot.Item.IsNone) 
                continue;

            foreach (var member in party.WalkOrder)
            {
                var id = new InventoryId(member.Id);
                if (inventoryManager.TryGiveItems(id, slot, null, false) > 0)
                    Raise(new InventoryChangedEvent(id)); // At once: how much he carries now decides about the next thing

                if (slot.Item.IsNone)
                    break;
            }
        }

        Raise(new InventoryChangedEvent(e.Source));
    }

    /// <summary>Everybody gives or gets the same. Whoever can't pay keeps what he has, and the chain is told so (Set_party_gold)</summary>
    void ChangeShared(Func<Inventory, ItemSlot> getSlot, NumericOperation operation, ushort amount, bool isFood = false)
    {
        var members = Resolve<IParty>().StatusBarOrder;
        int most = members.Count * ServiceRules.MaxCarried;
        int total = members.Sum(x => (int)getSlot(_getInventory(new InventoryId(x.Id))).Amount);
        bool isPossible = operation.IsValidUnbounded(total, amount, most);
        if (isPossible)
            Share(getSlot, operation.ApplyUnbounded(total, amount, most) - total, isFood);
        SetLastResult(isPossible);
    }

    void Share(Func<Inventory, ItemSlot> getSlot, int amount, bool isFood = false)
    {
        var members = Resolve<IParty>().StatusBarOrder.Select(x => x.Id).ToArray();
        var slots = members.Select(x => getSlot(_getInventory(new InventoryId(x)))).ToArray();
        int conscious = Resolve<IParty>().StatusBarOrder.Count(x => (x.Effective.Combat.Conditions & PlayerConditions.Unconscious) == 0);
        var result = ServiceRules.Share(
            slots.Select(x => (int)x.Amount).ToArray(),
            amount,
            ReadVar(V.User.Debug.OriginalFaults),
            isFood ? members.Length + conscious : 0);

        for (int i = 0; i < slots.Length; i++)
        {
            slots[i].Amount = (ushort)result[i];
            Raise(new InventoryChangedEvent(new InventoryId(members[i])));
        }
    }

    static void SetLastResult(bool result) => ((EventContext)Context).LastEventResult = result;

    int GetTotalItemCount(ItemId itemId)
    {
        var im = Resolve<IInventoryManager>();
        var party = Resolve<IParty>();
        return party.WalkOrder.Sum(x => im.GetItemCount(new InventoryId(x.Id), itemId));
    }

    PartyMemberId? ChangePartyItemAmount(ItemId itemId, NumericOperation operation, ushort amount, bool canMakeRoom = false)
    {
        int currentTotal = GetTotalItemCount(itemId);
        if (!operation.IsValidUnbounded(currentTotal, amount, int.MaxValue)) // All or nothing
        {
            SetLastResult(false);
            return null;
        }

        int newTotal = operation.Apply(currentTotal, amount);
        var delta = newTotal - currentTotal;

        if (delta > 0)
            return GiveToParty(itemId, (ushort)delta, canMakeRoom);
        if (delta < 0)
            return TakeFromParty(itemId, (ushort)-delta);

        SetLastResult(true);
        return null;
    }

    PartyMemberId? GiveToParty(ItemId itemId, ushort amount, bool canMakeRoom)
    {
        PartyMemberId? recipient = null;
        var party = Resolve<IParty>();
        var inventoryManager = Resolve<IInventoryManager>();
        var slot = new ItemSlot(new InventorySlotId(new InventoryId(InventoryType.Temporary, 0), 0));
        // Items CREATED by events (chest finds, change_used_item products, scripts) carry the
        // ITEMLIST template's initial charges — a lit torch arrives with its 3-hour lifetime,
        // a wand with its full charge count. Without this they arrive at 0 charges: torches
        // never burnt out and looted wands couldn't cast.
        byte charges = 0;
        if (itemId.Type == UAlbion.Config.AssetType.Item)
            charges = TryResolve<UAlbion.Formats.IAssetManager>()?.LoadItem(itemId)?.Charges ?? 0;
        slot.Set(itemId, amount, 0, charges);

        foreach (var member in party.WalkOrder)
        {
            ushort amountGiven = inventoryManager.TryGiveItems(new InventoryId(member.Id), slot, slot.Amount);

            if (amountGiven > 0)
            {
                Raise(new InventoryChangedEvent((InventoryId)member.Id));
                recipient = member.Id;
            }

            if (slot.Amount == 0)
                break;
        }

        // What lies on a map stays there if nobody has room for it. What the story gives would be lost
        if (canMakeRoom && slot.Amount > 0 && TryResolve<IGiftManager>() is { } gifts)
        {
            recipient = party.WalkOrder[0].Id;
            gifts.Give(new InventoryId(recipient.Value), slot);
            Raise(new InventoryChangedEvent((InventoryId)recipient.Value));
        }

        SetLastResult(slot.Amount == 0);
        return recipient;
    }

    PartyMemberId? TakeFromParty(ItemId itemId, ushort amount)
    {
        var party = Resolve<IParty>();
        var inventoryManager = Resolve<IInventoryManager>();
        var slot = new ItemSlot(new InventorySlotId(new InventoryId(InventoryType.Temporary, 0), 0));
        PartyMemberId? donor = null;

        foreach (var member in party.WalkOrder)
        {
            ushort amountTaken = inventoryManager.TryTakeItems(new InventoryId(member.Id), slot, itemId, amount);
            amount -= amountTaken;

            if (amountTaken > 0)
            {
                Raise(new InventoryChangedEvent((InventoryId)member.Id));
                donor = member.Id;
            }

            if (amount == 0)
                break;
        }
        // INV-03: `slot` is the accumulating acceptor (grows as items are taken), so success is
        // `amount == 0` (full requested quantity removed), NOT slot.Amount == 0 (which inverts it).
        SetLastResult(amount == 0);
        return donor;
    }

    void MapItemTransition(ItemId itemId, PartyMemberId recipientId)
    {
        var context = (EventContext)Context;
        if (context?.Source.AssetId.Type != AssetType.Map)
            return;

        var map = TryResolve<IMapManager>()?.Current;
        var window = TryResolve<IGameWindow>();
        var party = TryResolve<IParty>();
        var camera = TryResolve<ICameraProvider>()?.Camera;

        if (map == null || window == null || party == null || camera == null)
            return;

        var player = party[recipientId];
        var worldPosition = new Vector3(context.Source.X, context.Source.Y, 0) * map.TileSize;
        var normPosition = camera.ProjectWorldToNorm(worldPosition);
        var uiPosition = window.NormToUi(new Vector2(normPosition.X, normPosition.Y));

        Raise(new LinearItemTransitionEvent(itemId,
            (int)uiPosition.X,
            (int)uiPosition.Y,
            (int)player.StatusBarUiPosition.X,
            (int)player.StatusBarUiPosition.Y,
            null));
    }
}
