using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Veldrid.Sdl2;
using Veldrid.StartupUtilities;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid.Events;

namespace UAlbion.Core.Veldrid;

sealed class WindowHolder : Component, IDisposable
{
    readonly InputEvent _inputEvent = new();
    readonly WindowMode _mode;
    Sdl2Window _window;
    DateTime _lastTitleUpdateTime;
    Vector2? _pendingCursorUpdate;
    WindowState _lastState;
    public Sdl2Window Window => _window;
    public string WindowTitle { get; set; }

    public WindowHolder()
    {
        _mode = AttachChild(new WindowMode());
        On<SetCursorPositionEvent>(e    => _pendingCursorUpdate = new Vector2(e.X, e.Y));
        On<ShowHardwareCursorEvent>(e   => { if (_window != null) _window.CursorVisible = e.Show; });
        On<ToggleResizableEvent>(_      => { if (_window != null) _window.Resizable = !_window.Resizable; });
        On<ToggleVisibleBorderEvent>(_  => { if (_window != null) _window.BorderVisible = !_window.BorderVisible; });
        On<SetWindowSizeEvent>(e =>
        {
            if (_window == null || e.Width < 1 || e.Height < 1) return;
            if (State == WindowState.BorderlessFullScreen) // The size only means something in a window
                Raise(new SetFullscreenEvent(false));
            if (State == WindowState.Maximized)
                Sdl.Restore(_window.SdlWindowHandle);
            _window.Width = e.Width;
            _window.Height = e.Height;
        });
        On<ConfineMouseToWindowEvent>(e => { if (_window != null) Sdl2Native.SDL_SetWindowGrab(_window.SdlWindowHandle, e.Enabled); });
        On<RenderSystemChangedEvent>(_  => { if (_window != null) Raise(new WindowResizedEvent(_window.Width, _window.Height)); });
        On<SetRelativeMouseModeEvent>(e =>
        {
            if (_window == null) return;
            Sdl2Native.SDL_SetRelativeMouseMode(e.Enabled);
            if (!e.Enabled)
                Sdl2Native.SDL_WarpMouseInWindow(_window.SdlWindowHandle, _window.Width / 2, _window.Height / 2);
        });
    }

    // Of a minimised full screen SDL says both
    WindowState State => (Sdl2Native.SDL_GetWindowFlags(_window.SdlWindowHandle) & SDL_WindowFlags.Minimized) != 0 ? WindowState.Minimized : _window.WindowState;

    sealed class Control(WindowHolder holder) : IWindowControl
    {
        public bool IsFullscreen
        {
            get => holder._window.WindowState == WindowState.BorderlessFullScreen;
            set
            {
                if (value && IsMaximized) // Otherwise Windows would forget the place of the window itself
                    Sdl.Restore(holder._window.SdlWindowHandle);
                holder._window.WindowState = value ? WindowState.BorderlessFullScreen : WindowState.Normal;
            }
        }

        public bool IsMaximized => holder.State == WindowState.Maximized;
        public bool IsMinimized => holder.State == WindowState.Minimized;
        public void Maximize() => holder._window.WindowState = WindowState.Maximized;
        public Rectangle Place => new(holder._window.X, holder._window.Y, holder._window.Width, holder._window.Height);
    }

    public void CreateWindow()
    {
        if (_window != null)
            return;

        Sdl2Native.SDL_Init(SDLInitFlags.Video);
        Sdl2Native.SDL_SetHint("SDL_VIDEO_MINIMIZE_ON_FOCUS_LOSS", "0"); // Whoever changes to another window with Alt+Tab only wants to look there
        var (place, state) = _mode.GetStart(Sdl.GetScreens());
        var windowInfo = new WindowCreateInfo
        {
            X = place.X,
            Y = place.Y,
            WindowWidth = place.Width,
            WindowHeight = place.Height,
            WindowInitialState = state,
            WindowTitle = "UAlbion"
        };

        _window = VeldridStartup.CreateWindow(ref windowInfo);
        _window.Moved += _ => _mode.Remember();
        _window.Resized += () =>
        {
            var state = State;
            if (_lastState != state)
            {
                if (state == WindowState.Minimized)
                    Raise(new WindowHiddenEvent());
                else
                    Raise(new WindowShownEvent());

                _lastState = state;
            }

            if (state == WindowState.Minimized) // There is nothing to draw on until it comes back
                return;

            _mode.Remember();
            Raise(new WindowResizedEvent(_window.Width, _window.Height));
        };

        _window.Closed      += () => Raise(new WindowClosedEvent());
        _window.FocusGained += () => Raise(new FocusGainedEvent());
        _window.FocusLost   += () => Raise(new FocusLostEvent());
        _lastState = State;
        _mode.Window = new Control(this);
        Raise(new WindowResizedEvent(_window.Width, _window.Height));
    }

    void SetTitle()
    {
        if (DateTime.UtcNow - _lastTitleUpdateTime <= TimeSpan.FromSeconds(1))
            return;

        var engine = Resolve<IEngine>();
        _window.Title = $"{WindowTitle} - {engine.FrameTimeText}";
        _lastTitleUpdateTime = DateTime.UtcNow;
    }

    public void Dispose() => _window?.Close();

    /// <summary>The game counts in pixels of its picture, Windows in those of the window. The other way round it is done by the InputRouter</summary>
    internal static Vector2 ToWindow(Vector2 picture, IGameWindow window) => picture / (window?.PictureScale ?? Vector2.One);

    public void PumpEvents(double deltaSeconds)
    {
        SetTitle();
        using (PerfTracker.FrameEvent("SDL events"))
            Sdl2Events.ProcessEvents();

        var snapshot = _window.PumpEvents();

        if (_window == null) // Check if the window was closed while pumping events
            return;

        if (_pendingCursorUpdate.HasValue && _window.Focused)
        {
            using (PerfTracker.FrameEvent("Warping mouse"))
            {
                var position = ToWindow(_pendingCursorUpdate.Value, TryResolve<IGameWindow>());
                Sdl2Native.SDL_WarpMouseInWindow(_window.SdlWindowHandle, (int)position.X, (int)position.Y);

                _pendingCursorUpdate = null;
            }
        }
        else PerfTracker.Skip();

        using (PerfTracker.FrameEvent("Raising input event"))
        {
            _inputEvent.DeltaSeconds = deltaSeconds;
            _inputEvent.MouseDelta = _window.MouseDelta;
            _inputEvent.Snapshot = snapshot;
            Raise(_inputEvent);
        }
    }

    /// <summary>What the library doesn't offer</summary>
    static unsafe class Sdl
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetUsableBounds(int display, int* rectangle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void RestoreWindow(nint window);
        static readonly GetUsableBounds UsableBounds = Sdl2Native.LoadFunction<GetUsableBounds>("SDL_GetDisplayUsableBounds");
        static readonly RestoreWindow RestoreFunction = Sdl2Native.LoadFunction<RestoreWindow>("SDL_RestoreWindow");

        public static void Restore(nint window) => RestoreFunction(window);
        public static List<Rectangle> GetScreens()
        {
            var screens = new List<Rectangle>();
            var place = stackalloc int[4];
            for (int i = 0; i < Sdl2Native.SDL_GetNumVideoDisplays(); i++)
                if (UsableBounds(i, place) == 0)
                    screens.Add(new Rectangle(place[0], place[1], place[2], place[3]));

            return screens;
        }
    }
}
