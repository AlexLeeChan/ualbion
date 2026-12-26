using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>With every picture as long as a key is held</summary>
[Event("scroll_map", "Scrolls the map of a dungeon, e.g. 1 0 = to the right. 2 is twice as fast")]
public class ScrollMapEvent(int x, int y) : GameEvent, IVerboseEvent
{
    [EventPart("x")] public int X { get; } = x;
    [EventPart("y")] public int Y { get; } = y;
}
