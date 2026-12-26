using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>While the map of a dungeon is open</summary>
[Event("show_party_on_map", "Scrolls the map of a dungeon to where the party is")]
public class ShowPartyOnMapEvent : GameEvent { }
