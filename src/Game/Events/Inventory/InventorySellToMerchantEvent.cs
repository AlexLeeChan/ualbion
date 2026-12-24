using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;

namespace UAlbion.Game.Events.Inventory;

/// <summary>The player sells something to the merchant whose shop is open. If there are several he is asked how many.</summary>
[Event("inv:sell_to_merchant")]
public class InventorySellToMerchantEvent : InventorySlotEvent
{
    public InventorySellToMerchantEvent(InventoryId id, ItemSlotId slotId) : base(id, slotId) { }
}
