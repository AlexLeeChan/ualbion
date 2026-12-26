using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Status;
using UAlbion.Game.Input;
using UAlbion.Game.Tests;
using UAlbion.Game.Veldrid.Input;
using Veldrid.Sdl2;

namespace UAlbion.Tests;

/// <summary>The game with the mouse as it is in the real one: a pointer in pixels of the window, buttons that are pressed, held and released, and everything that listens to them</summary>
sealed class MouseGame
{
    readonly List<MouseButtonEvent> _buttons = [];
    MouseButton _down;
    Vector2 _pointer;

    public HeadlessGame Game { get; } = new(true);
    public EventExchange Exchange => Game.Exchange;
    public InputManager Input { get; } = new();
    public CursorManager Cursor { get; } = new();
    public UAlbion.Game.Gui.Controls.ContextMenu Menu { get; } = new();
    public bool IsMenuOpen => ConversationPlayer.Descendants(Menu).Any();
    public List<IEvent> Deeds { get; } = []; // What the party does because of the mouse

    // Over a text at the top, the map, a portrait, the middle of the status bar, two corners, and beside the picture of the original in a wide window
    public static readonly (int X, int Y)[] Places = [(180, 12), (180, 120), (60, 100), (18, 215), (270, 215), (3, 3), (356, 188), (-20, 100), (375, 60)];

    public MouseGame(string map, int width = 1920, int height = 1080)
    {
        Resize(width, height);
        ((MockCursorManager)Exchange.Resolve<ICursorManager>()).Remove();
        Exchange.Attach(Cursor).Attach(new SelectionManager()).Attach(HeadlessGame.Full ? new Container("none") : new UAlbion.Game.Gui.HoverKeeper()).Attach(Input
            .RegisterInputMode(InputMode.World2D, new World2DInputMode())
            .RegisterInputMode(InputMode.ContextMenu, new ContextMenuInputMode())
            .RegisterMouseMode(MouseMode.Normal2D, new Normal2DMouseMode())
            .RegisterMouseMode(MouseMode.Normal3D, new Normal3DMouseMode())
            .RegisterMouseMode(MouseMode.MouseLook, new MouseLookMouseMode())
            .RegisterMouseMode(MouseMode.RightButtonHeld, new RightButtonHeldMouseMode())
            .RegisterMouseMode(MouseMode.ContextMenu, new ContextMenuMouseMode())
            .RegisterMouseMode(MouseMode.Film, new FilmMouseMode()));
        Exchange.Attach(new InputBinder()).Attach(HeadlessGame.Full ? new Container("none") : new StatusBar()).Attach(Menu);
        Game.Do($"new_game {map}");
        Game.Do("dismiss_message");
        for (byte i = 0; i < 96; i++) // Nobody comes along and begins to talk
            Raise(new NpcOffEvent(i));
        Game.Run(0.3f);
        Game.Observer.Errors.Clear();
        Exchange.Attach(new AdHocComponent("deeds", x =>
        {
            x.On<PartyMoveEvent>(Deeds.Add);
            x.On<PartyMove3DEvent>(e => { if (e.Velocity != Vector2.Zero || e.Yaw != 0) Deeds.Add(e); });
            x.On<PartyTurn3DEvent>(Deeds.Add);
            x.On<PartyLook3DEvent>(Deeds.Add);
            x.On<InventoryOpenEvent>(Deeds.Add);
            x.On<SetPartyLeaderEvent>(Deeds.Add);
            x.On<PushMouseModeEvent>(e => { if (e.Mode == MouseMode.RightButtonHeld) Deeds.Add(e); });
        }));
    }

    public IGameWindow Window => Exchange.Resolve<IGameWindow>();
    public void Raise(IEvent e) => Exchange.Raise(e, null);
    public void Resize(int width, int height) => ((GameWindow)Window).ResizeWindow(width, height);

    /// <summary>One picture of the game</summary>
    public void Frame()
    {
        Raise(new MouseInputEvent
        {
            DeltaSeconds = 1 / 30.0f,
            MousePosition = _pointer,
            MouseEvents = _buttons.ToList(),
            Snapshot = new InputSnapshot { MousePosition = _pointer, MouseDown = _down }
        });
        _buttons.Clear();
        Game.Run(0.03f);
        Raise(new PrepareFrameEvent());
    }

    public void Frames(int count) { for (int i = 0; i < count; i++) Frame(); }

    /// <param name="place">In points of the original</param>
    public void Point((int X, int Y) place)
    {
        _pointer = Window.NormToPixel(Window.UiToNorm(new Vector2(place.X + 0.5f, place.Y + 0.5f)));
        Raise(new SetCursorPositionEvent((int)_pointer.X, (int)_pointer.Y));
        Frame();
    }

    /// <summary>Where the pointer meets such a part of the screen: the middle of it</summary>
    public (int X, int Y) Find(Func<IComponent, bool> isIt)
    {
        var places = new List<(int X, int Y)>();
        var hits = new List<Selection>();
        for (int y = 1; y < 240; y += 3)
            for (int x = 1; x < 360; x += 3)
            {
                hits.Clear();
                Exchange.Resolve<ISelectionManager>().CastRayFromScreenSpace(hits, Window.NormToPixel(Window.UiToNorm(new Vector2(x + 0.5f, y + 0.5f))), false, false);
                if (hits.Exists(h => h.Target is IComponent c && isIt(c)))
                    places.Add((x, y));
            }

        return places.Count == 0 ? throw new InvalidOperationException("Nowhere on the screen") : ((places.Min(x => x.X) + places.Max(x => x.X)) / 2, (places.Min(x => x.Y) + places.Max(x => x.Y)) / 2);
    }

    public void Press(MouseButton button = MouseButton.Left) { _down |= button; _buttons.Add(new MouseButtonEvent(0, 0, button, true, 1)); Frame(); }
    public void Release(MouseButton button = MouseButton.Left) { _down &= ~button; _buttons.Add(new MouseButtonEvent(0, 0, button, false, 1)); Frame(); }
    public void Click(MouseButton button = MouseButton.Left) { Press(button); Release(button); }
    /// <summary>A key is held for so many pictures of the game</summary>
    public void Hold(Key key, int frames, ModifierKeys modifiers = ModifierKeys.None)
    {
        // Shift is a key as well, and the held ones are asked for
        Key[] keys = (modifiers & ModifierKeys.LeftShift) != 0 ? [Key.LeftShift, key] : [key];
        Raise(new KeyboardInputEvent { KeyEvents = keys.Select(x => new KeyEvent(0, 0, true, false, x, default, modifiers)).ToList(), InputEvents = [] });
        Frame();
        for (int i = 1; i < frames; i++)
        {
            Raise(new KeyboardInputEvent { KeyEvents = [], InputEvents = [] });
            Frame();
        }

        Raise(new KeyboardInputEvent { KeyEvents = keys.Select(x => new KeyEvent(0, 0, false, false, x, default, modifiers)).ToList(), InputEvents = [] });
    }

    /// <param name="repeats">Windows says so many times that the key is still down. After half a second it begins with about 30 in a second</param>
    public void Type(Key key, ModifierKeys modifiers = ModifierKeys.None, int repeats = 0)
    {
        for (int i = 0; i <= repeats; i++)
        {
            Raise(new KeyboardInputEvent { KeyEvents = [new KeyEvent(0, 0, true, i > 0, key, default, modifiers)], InputEvents = [] });
            if (repeats > 0)
                Frame();
        }

        Raise(new KeyboardInputEvent { KeyEvents = [new KeyEvent(0, 0, false, false, key, default, modifiers)], InputEvents = [] });
        Frame();
    }
}
