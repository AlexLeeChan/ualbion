using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;

namespace UAlbion.Game.Events.Inventory;

/// <summary>The merchant sells, the player buys. If there are several he is asked how many he wants.</summary>
[Event("inv:sell")]
public class InventorySellEvent : InventorySlotEvent
{
    public InventorySellEvent(InventoryId inventoryId, ItemSlotId slotId) 
        : base(inventoryId, slotId) { }
}