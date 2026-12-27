using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>Give somebody life and spell points as if he had slept, without any time passing</summary>
[Event("recuperate")]
public class RecuperateEvent(PartyMemberId memberId, int percent) : GameEvent
{
    [EventPart("member")] public PartyMemberId MemberId { get; } = memberId;
    [EventPart("percent")] public int Percent { get; } = percent; // Of the maximum
}
