using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;

namespace UAlbion.Game.Events.Inventory;

[Event("inv:take_all", "Take everything from the given chest or from what is left behind, as much as the party can carry")]
public class InventoryTakeAllEvent(InventoryId source) : GameEvent
{
    [EventPart("source", "The chest to take from, or CombatLoot")] public InventoryId Source { get; } = source;
}
