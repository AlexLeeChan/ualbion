using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <param name="x">The square, or null for the one that the mouse points at</param>
/// <param name="y">Same</param>
public class ShowMapMenuEvent(int? x = null, int? y = null) : CancellableEvent
{
    public int? X { get; } = x;
    public int? Y { get; } = y;
}
