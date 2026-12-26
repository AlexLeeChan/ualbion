using System.Numerics;
using UAlbion.Api.Eventing;

namespace UAlbion.Game.Veldrid.Diag;

/// <summary>For tests over the harness: the pointer is at this place, wherever the real mouse is. Null gives it back to the mouse</summary>
public class HoldPointerEvent(Vector2? position) : Event, IVerboseEvent
{
    public Vector2? Position { get; } = position;
}
