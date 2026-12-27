using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>Something that a party member wears broke in a fight, and is taken off.</summary>
[Event("break_item_slot")]
public class BreakInventorySlotEvent : GameEvent
{
    public BreakInventorySlotEvent(PartyMemberId memberId, ItemSlotId slotId)
    {
        MemberId = memberId;
        SlotId = slotId;
    }

    [EventPart("member")] public PartyMemberId MemberId { get; }
    [EventPart("slot")] public ItemSlotId SlotId { get; }
}
