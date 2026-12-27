using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>A number for the portrait of somebody: positive if he was healed, negative if he was hurt</summary>
public record LifePointsChangedEvent(PartyMemberId MemberId, int Amount) : EventRecord, IVerboseEvent;
