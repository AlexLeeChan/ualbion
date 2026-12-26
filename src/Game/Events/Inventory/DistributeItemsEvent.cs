using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events.Inventory;

/// <summary>Somebody has left the party and gives back his equipment. The party takes what it wants.</summary>
[Event("inv:distribute", "Lets the party take the things of someone who has left it")]
public class DistributeItemsEvent(PartyMemberId id) : GameEvent, ILeftBehindEvent
{
    [EventPart("id")] public PartyMemberId PartyMemberId { get; } = id;
    public InventoryId Source => new(PartyMemberId);
}
