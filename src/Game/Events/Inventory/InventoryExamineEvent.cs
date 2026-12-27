using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events.Inventory;

[Event("inv:examine")]
public class InventoryExamineEvent : GameEvent
{
    public InventoryExamineEvent(ItemId id) => ItemId = id;
    [EventPart("item_id", "The item to examine")] public ItemId ItemId { get; }
    /// <summary>The thing itself, null if only its kind is known. Whether it is cursed or has been examined by magic is up to the thing</summary>
    public IReadOnlyItemSlot Slot { get; init; }
}
