using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("map_init", "Emitted after the map has been loaded to trigger any MapInit event chains")]
public class MapInitEvent : Event
{
    /// <summary>
    /// The map belongs to a saved game. What its MapInit chains do has already happened and is part of the save, so
    /// they must not run again.
    /// </summary>
    public bool IsSavedGame { get; init; }
}