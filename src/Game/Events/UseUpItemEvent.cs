using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>
/// Uses up one of the things that a party member holds ready in this place, e.g. an arrow. As long as there are more of
/// them in the backpack it is one of those.
/// </summary>
[Event("use_up_item")]
public class UseUpItemEvent : GameEvent
{
    public UseUpItemEvent(PartyMemberId memberId, ItemSlotId slotId)
    {
        MemberId = memberId;
        SlotId = slotId;
    }

    [EventPart("member")] public PartyMemberId MemberId { get; }
    [EventPart("slot")] public ItemSlotId SlotId { get; }
}
