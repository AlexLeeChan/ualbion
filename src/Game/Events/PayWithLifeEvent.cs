using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>A member of the party gives life points for a spell, as he hasn't got enough spell points. God mode doesn't save him from that</summary>
[Event("pay_with_life", "Take life points from a member of the party as the price of a spell")]
public class PayWithLifeEvent(PartyMemberId memberId, ushort amount) : GameEvent
{
    [EventPart("member")] public PartyMemberId MemberId { get; } = memberId;
    [EventPart("amount")] public ushort Amount { get; } = amount;
}
