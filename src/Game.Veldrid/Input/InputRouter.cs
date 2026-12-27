using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Game.Veldrid.Diag;

namespace UAlbion.Game.Veldrid.Input;

/// <summary>
/// Passes the keys and the mouse of the window on to the game, which counts in pixels of its picture. When the debug windows are shown ImGuiGameWindow does it.
/// </summary>
public class InputRouter : Component
{
    readonly MouseInputEvent _mouseEvent = new();
    readonly KeyboardInputEvent _keyboardEvent = new();

    Vector2? _held;

    public InputRouter()
    {
        On<HoldPointerEvent>(e => _held = e.Position);
        On<InputEvent>(OnInput);
    }

    void OnInput(InputEvent e)
    {
        _keyboardEvent.DeltaSeconds = e.DeltaSeconds;
        _keyboardEvent.InputEvents = e.Snapshot.InputEvents;
        _keyboardEvent.KeyEvents = e.Snapshot.KeyEvents;
        Raise(_keyboardEvent);

        _mouseEvent.DeltaSeconds = e.DeltaSeconds;
        _mouseEvent.MouseDelta = e.MouseDelta;
        _mouseEvent.WheelDelta = e.Snapshot.WheelDelta;
        _mouseEvent.MousePosition = _held ?? e.Snapshot.MousePosition * (TryResolve<IGameWindow>()?.PictureScale ?? Vector2.One);
        _mouseEvent.MouseEvents = e.Snapshot.MouseEvents;
        _mouseEvent.Snapshot = e.Snapshot;
        Raise(_mouseEvent);
    }
}
