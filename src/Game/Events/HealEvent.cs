using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>
/// A member of the party gets life points back, by magic or in his sleep. The portrait shows the whole number, even if he
/// didn't need all of them. Whoever was unconscious wakes up.
/// </summary>
[Event("heal", "Give life points back to a member of the party")]
public class HealEvent(PartyMemberId memberId, ushort amount) : GameEvent
{
    [EventPart("member")] public PartyMemberId MemberId { get; } = memberId;
    [EventPart("amount")] public ushort Amount { get; } = amount;
}
