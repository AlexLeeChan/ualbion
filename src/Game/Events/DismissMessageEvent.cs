using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>For the window on top, see <see cref="UAlbion.Game.Gui.Controls.ModalDialog"/></summary>
[Event("dismiss_message")]
public class DismissMessageEvent : GameEvent
{
    /// <summary>Some window has taken it. The one behind that is on top now, but it isn't meant</summary>
    public bool IsHandled { get; set; }
}