using System.Collections.Generic;
using Veldrid.Sdl2;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Game.Events;

namespace UAlbion.Game.Veldrid.Input;

public class ContextMenuMouseMode : Component
{
    readonly List<Selection> _hits = [];
    readonly UiLeftClickEvent _leftClickEvent = new();
    readonly UiLeftReleaseEvent _leftReleaseEvent = new();
    readonly UiRightClickEvent _rightClickEvent = new();

    public ContextMenuMouseMode() => On<MouseInputEvent>(OnInput);
    protected override void Subscribed()
    {
        Raise(new SetCursorEvent(Base.CoreGfx.Cursor));
    }

    void OnInput(MouseInputEvent e)
    {
        _hits.Clear();
        Resolve<ISelectionManager>()?.CastRayFromScreenSpace(_hits, e.MousePosition, false, true);
        if (_hits.Count > 0 && e.CheckMouse(MouseButton.Left, true))
            Distribute(_leftClickEvent, _hits, x => x.Target as IComponent);

        if (e.CheckMouse(MouseButton.Left, false))
            Raise(_leftReleaseEvent);

        if (_hits.Count > 0 && e.CheckMouse(MouseButton.Right, true)) // For the menu alone, and not for whatever is open behind it
            Distribute(_rightClickEvent, _hits, x => x.Target as IComponent);
    }
}
