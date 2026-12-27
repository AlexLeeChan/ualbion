using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

[Event("load_map", null, "lm")]
public class LoadMapEvent : GameEvent
{
    public LoadMapEvent(MapId mapId) { MapId = mapId; }
    [EventPart("id")] public MapId MapId { get; }

    /// <summary>The party doesn't enter the map, but continues a saved game on it</summary>
    public bool IsSavedGame { get; init; }
}