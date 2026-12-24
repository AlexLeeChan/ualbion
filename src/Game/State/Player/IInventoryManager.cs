using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.State.Player;

public interface IInventoryManager
{
    ReadOnlyItemSlot ItemInHand { get; }
    MerchantEvent ActiveMerchant { get; } // Null unless his shop is open
    TextId WhyNotBuy(InventorySlotId id); // The reason why something can't be bought from the active merchant, or none
    TextId WhyNotSell(InventorySlotId id); // The same for selling
    InventoryAction GetInventoryAction(InventorySlotId id);
    int GetItemCount(InventoryId id, ItemId item);
    ushort TryGiveItems(InventoryId id, ItemSlot donor, ushort? amount, bool canBeTooHeavy = false); // Return the number of items that were given
    ushort TryTakeItems(InventoryId id, ItemSlot acceptor, ItemId item, ushort? amount); // Return the number of items that were taken
    bool HasUseChain(ItemId itemId); // gates the context menu's generic "Use" verb
}