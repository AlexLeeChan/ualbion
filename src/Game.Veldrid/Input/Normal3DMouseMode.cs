using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Base;
using UAlbion.Core;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Input;
using Veldrid.Sdl2;

namespace UAlbion.Game.Veldrid.Input;

public class Normal3DMouseMode : Component
{
    bool _isWalking;
    readonly PartyMove3DEvent _moveEvent = new();
    readonly UiLeftClickEvent _uiLeftClickEvent = new();
    readonly UiLeftReleaseEvent _uiLeftReleaseEvent = new();
    readonly UiRightClickEvent _uiRightClickEvent = new();
    readonly UiRightReleaseEvent _rightReleaseEvent = new();
    readonly UiScrollEvent _uiScrollEvent = new(0);
    readonly UiMouseMoveEvent _uiMouseMoveEvent = new(0, 0);
    readonly List<Selection> _hits = [];

    public Normal3DMouseMode()
    {
        On<MouseInputEvent>(OnInput);
    }

    protected override void Subscribed()
    {
        Raise(new SetCursorEvent(CoreGfx.CursorSelected));
    }

    void OnInput(MouseInputEvent e)
    {
        var window = Resolve<IGameWindow>();
        var normPosition = window.PixelToNorm(e.MousePosition);
        var pointer = window.NormToUi(normPosition);
        Vector2 uiPosition = pointer;
        uiPosition.X = Math.Clamp(uiPosition.X, 0, UiConstants.UiExtents.Width - 1);
        uiPosition.Y = Math.Clamp(uiPosition.Y, 0, UiConstants.UiExtents.Height - 1);

        _hits.Clear();
        Resolve<ISelectionManager>()?.CastRayFromScreenSpace(_hits, e.MousePosition, false, true);

        // A text or a question is open, and the click is meant for that. Afterwards one doesn't walk before the button is pressed again (Wait_4_unclick)
        bool isBlocked = _hits.Exists(x => x.Target is ISelectionBlocker);
        bool justPressed = e.CheckMouse(MouseButton.Left, true);
        if (isBlocked || justPressed || !e.IsMouseDown(MouseButton.Left))
            _isWalking = false;

        // Whoever begins to walk can go on doing so at the edges
        var zone = isBlocked ? View3DZone.StatusBar : _isWalking ? View3DZones.Find(uiPosition) : View3DZones.FindWithCorners(uiPosition);
        if (justPressed && !View3DZones.IsButton(zone))
            _isWalking = true;

        var cursor = GetCursorForZone(zone);

        if (Resolve<ICursorManager>().CursorId != cursor)
            Raise(new SetCursorEvent(cursor));

        if (e.IsMouseDown(MouseButton.Left))
            HandleZone(zone, uiPosition, justPressed);

        // Clicks are targeted, releases are broadcast. e.g. if you click and drag a slider and move outside
        // its hover area, then it should switch to "ClickedBlurred". If you then release the button while
        // still outside its hover area and releases were broadcast, it would never receive the release and
        // it wouldn't be able to transition back to Normal
        if (_hits.Count > 0)
        {
            if (e.CheckMouse(MouseButton.Right, true))
                Distribute(_uiRightClickEvent, _hits, x => x.Target as IComponent);

            if (e.CheckMouse(MouseButton.Left, true))
                Distribute(_uiLeftClickEvent, _hits, x => x.Target as IComponent);

            if ((int)e.WheelDelta.Y != 0)
            {
                _uiScrollEvent.Delta = (int)e.WheelDelta.Y;
                Distribute(_uiScrollEvent, _hits, x => x.Target as IComponent);
            }
        }

        if (e.CheckMouse(MouseButton.Left, false))
            Raise(_uiLeftReleaseEvent);

        var (x, y) = ((int)pointer.X, (int)pointer.Y);
        if ((_uiMouseMoveEvent.X, _uiMouseMoveEvent.Y) == (x, y))
            return;

        (_uiMouseMoveEvent.X, _uiMouseMoveEvent.Y) = (x, y);
        Raise(_uiMouseMoveEvent); // Whoever drags the handle of a slider needs it, as in 2D
    }

    void HandleZone(View3DZone zone, Vector2 position, bool justPressed)
    {
        if (!View3DZones.IsButton(zone))
        {
            if (!_isWalking)
                return;

            (_moveEvent.Velocity, _moveEvent.Yaw) = View3DZones.GetMovement(zone, position);
            Raise(_moveEvent);
            return;
        }

        if (!justPressed)
            return;

        switch (zone)
        {
            case View3DZone.Left90: Raise(new PartyTurn3DEvent(-90)); break;
            case View3DZone.Right90: Raise(new PartyTurn3DEvent(90)); break;
            case View3DZone.Left180: Raise(new PartyTurn3DEvent(-180)); break;
            case View3DZone.Right180: Raise(new PartyTurn3DEvent(180)); break;
            case View3DZone.LookUp: Raise(new PartyLook3DEvent(1)); break;
            case View3DZone.LookDown: Raise(new PartyLook3DEvent(-1)); break;
        }
    }

    static SpriteId GetCursorForZone(View3DZone zone) =>
        zone switch
        {
            View3DZone.None => CoreGfx.CursorSelected,
            View3DZone.Forward => CoreGfx.Cursor3dUp,
            View3DZone.Back => CoreGfx.Cursor3dDown,
            View3DZone.TurnLeft => CoreGfx.Cursor3dTurnLeft90,
            View3DZone.TurnRight => CoreGfx.Cursor3dTurnRight90,
            View3DZone.StrafeLeft => CoreGfx.Cursor3dLeft,
            View3DZone.StrafeRight => CoreGfx.Cursor3dRight,
            View3DZone.ForwardLeft => CoreGfx.CursorUpLeft,
            View3DZone.ForwardRight => CoreGfx.CursorUpRight,
            View3DZone.BackLeft => CoreGfx.Cursor3dTurnLeft180,
            View3DZone.BackRight => CoreGfx.Cursor3dTurnRight180,
            View3DZone.Left90 => CoreGfx.ArrowTurnLeft90,
            View3DZone.Right90 => CoreGfx.ArrowTurnRight90,
            View3DZone.Left180 => CoreGfx.ArrowTurnLeft180,
            View3DZone.Right180 => CoreGfx.ArrowTurnRight180,
            View3DZone.LookUp => CoreGfx.ArrowLookUp,
            View3DZone.LookDown => CoreGfx.ArrowLookDown,
            View3DZone.StatusBar => CoreGfx.Cursor,
            _ => CoreGfx.Cursor
        };
}
