using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>
/// Something else is about to be shown: the map, the inventory, a fight, the main menu or the map of another game. Everything of the old screen is still there
/// </summary>
public record ScreenEndingEvent : EventRecord;
