using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("pop_mouse_mode", "Emitted to restore a previously active mouse mode")]
public class PopMouseModeEvent : GameEvent
{
    /// <summary>The right button has been released, and not the screen left that it was held in</summary>
    public bool IsOfButton { get; init; }
}
