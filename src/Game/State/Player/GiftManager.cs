using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Text;

namespace UAlbion.Game.State.Player;

public class GiftManager : GameServiceComponent<IGiftManager>, IGiftManager
{
    readonly Func<InventoryId, Inventory> _getInventory;
    readonly Func<ItemId, ItemData> _getItem;
    readonly Queue<IText> _news = new();

    public GiftManager(Func<InventoryId, Inventory> getInventory, Func<ItemId, ItemData> getItem)
    {
        _getInventory = getInventory ?? throw new ArgumentNullException(nameof(getInventory));
        _getItem = getItem ?? throw new ArgumentNullException(nameof(getItem));
        On<SessionEndingEvent>(_ => _news.Clear());
    }

    // Nobody asks for the weight. If it is too much the party can put something down afterwards
    public ushort Give(InventoryId id, ItemSlot gift)
    {
        ArgumentNullException.ThrowIfNull(gift);
        var (what, wanted) = (gift.Item, gift.Amount);
        var manager = Resolve<IInventoryManager>();
        int given = manager.TryGiveItems(id, gift, gift.Amount, true);
        if (what.Type != AssetType.Item || Member(id) is not { } receiver)
            return (ushort)given;

        while (given < wanted && MakeRoom(receiver, what))
            given += manager.TryGiveItems(id, gift, gift.Amount, true);

        // Nothing could go, so somebody else keeps the gift for him
        if (given < wanted)
            given += GiveToOthers(receiver, gift);

        if (given < wanted)
            Add(Base.UAlbionString.NoRoomForGift, receiver, what, wanted - given);

        return (ushort)given;
    }

    IPlayer Member(InventoryId id) => id.Type == InventoryType.Player ? TryResolve<IParty>()?.StatusBarOrder.FirstOrDefault(x => x.Id.Id == id.Id) : null;

    bool MakeRoom(IPlayer receiver, ItemId gift)
    {
        var slots = _getInventory(new InventoryId(receiver.Id)).BackpackSlots.ToList();
        if (slots.Any(x => x.Item.IsNone)) // Something else keeps the gift from being put there
            return false;

        if (JoinHeaps(slots))
            return true;

        if (FindLeastValuable(slots, gift) is not { } slot)
            return false;

        GiveToOthers(receiver, slot);
        if (slot.Item.IsNone)
            return true;

        Add(Base.UAlbionString.LeftBehind, receiver, slot.Item, slot.Amount);
        slot.Clear();
        return true;
    }

    int GiveToOthers(IPlayer receiver, ItemSlot slot)
    {
        int total = 0;
        foreach (var other in Resolve<IParty>().StatusBarOrder.Where(x => x.Id != receiver.Id))
        {
            if (slot.Item.IsNone)
                break;

            var what = slot.Item;
            var id = new InventoryId(other.Id);
            int amount = Resolve<IInventoryManager>().TryGiveItems(id, slot, slot.Amount, true);
            if (amount == 0)
                continue;

            total += amount;
            Raise(new InventoryChangedEvent(id));
            Add(Base.UAlbionString.GivenToAnother, receiver, what, amount, other);
        }

        return total;
    }

    // Two heaps of the same kind need only one place
    bool JoinHeaps(List<ItemSlot> slots)
    {
        foreach (var heaps in slots.Where(x => _getItem(x.Item).IsStackable && x.Amount < ItemSlot.MaxItemCount).GroupBy(x => x.Item))
        {
            var (first, others) = (heaps.First(), heaps.Skip(1));
            foreach (var other in others)
            {
                first.TransferFrom(other, other.Amount, _getItem);
                if (other.Item.IsNone)
                    return true;
                first = other; // The first one is full
            }
        }

        return false;
    }

    // By the price of the whole heap. If nobody pays anything for a thing, that doesn't say that it is useless
    ItemSlot FindLeastValuable(List<ItemSlot> slots, ItemId gift) => slots
        .Where(x => x.Item != gift && (_getItem(x.Item).Flags & ItemFlags.PlotItem) == 0)
        .OrderBy(x => _getItem(x.Item).Value == 0 ? 1 : 0)
        .ThenBy(x => _getItem(x.Item).Value * x.Amount)
        .FirstOrDefault();

    void Add(Base.UAlbionString text, IPlayer who, ItemId what, int amount, IPlayer other = null)
    {
        var language = ReadVar(V.User.Gameplay.Language);
        var name = Assets.LoadStringSafe(_getItem(what).Name);
        var things = amount > 1 ? $"{amount} x {name}" : name;
        var me = who.Effective.GetName(language);
        var tf = Resolve<ITextFormatter>();
        _news.Enqueue(other == null
            ? tf.Format(TextId.From(text), me, things)
            : tf.Format(TextId.From(text), me, things, other.Effective.GetName(language)));
    }

    public async AlbionTask Tell()
    {
        while (_news.TryDequeue(out var text))
            await RaiseA(new ShowMessageEvent(text));
    }
}
