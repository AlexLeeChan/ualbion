using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>
/// The party on a 2D map has been put somewhere or turned round. The figures follow at once: a text may come next, it stops the clock,
/// and then they would stay away as long as it can be read
/// </summary>
[Event("party_placed")]
public class PartyPlacedEvent : GameEvent, IVerboseEvent;
