using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Core.Events;
using Veldrid.Sdl2;

namespace UAlbion.Core.Veldrid;

/// <summary>What <see cref="WindowMode"/> has to know of a window, so that tests don't need one</summary>
interface IWindowControl
{
    bool IsFullscreen { get; set; }
    bool IsMaximized { get; }
    bool IsMinimized { get; }

    /// <summary>The picture without the frame, in pixels of the desktop</summary>
    Rectangle Place { get; }
    void Maximize();
}

/// <summary>
/// Whether the game fills the screen or is in a window, and where that window is. All of it is remembered. The place and the size are always those of the
/// window as the player has made it, never those of the full screen or of a maximised window: that is where it goes back to.
/// </summary>
sealed class WindowMode : Component
{
    const int TitleHeight = 30; // About so much is above the picture
    const int Reachable = 100; // So much of the title has to be on a screen, or nobody could move the window

    public WindowMode()
    {
        On<ToggleFullscreenEvent>(_ => Change(!(Window?.IsFullscreen ?? ReadVar(V.Core.Ui.Fullscreen))));
        On<SetFullscreenEvent>(e => Change(e.IsFullscreen));
    }

    public IWindowControl Window { get; set; }

    void Change(bool isFullscreen)
    {
        V.Core.Ui.Fullscreen.Write(Resolve<ISettings>(), isFullscreen);
        if (Window != null && Window.IsFullscreen != isFullscreen)
        {
            bool wasMaximized = ReadVar(V.Core.Ui.WindowMaximized);
            Window.IsFullscreen = isFullscreen;
            if (!isFullscreen && wasMaximized && !Window.IsMaximized)
                Window.Maximize();
        }

        Raise(new FullscreenChangedEvent(isFullscreen));
        Raise(new SaveSettingsEvent());
    }

    /// <summary>To be called whenever the window has been moved or its size has changed</summary>
    public void Remember()
    {
        if (Window == null || Window.IsMinimized || Window.IsFullscreen)
            return;

        var settings = Resolve<ISettings>();
        V.Core.Ui.WindowMaximized.Write(settings, Window.IsMaximized);
        if (!Window.IsMaximized)
            Write(settings, Window.Place);
    }

    static void Write(ISettings settings, Rectangle place)
    {
        V.Core.Ui.WindowPosX.Write(settings, place.X);
        V.Core.Ui.WindowPosY.Write(settings, place.Y);
        V.Core.Ui.WindowWidth.Write(settings, place.Width);
        V.Core.Ui.WindowHeight.Write(settings, place.Height);
    }

    /// <summary>How the program begins</summary>
    /// <param name="screens">What is free for windows on every screen, without the task bar. The first one is the main one</param>
    public (Rectangle Place, WindowState State) GetStart(IReadOnlyList<Rectangle> screens)
    {
        var saved = new Rectangle(ReadVar(V.Core.Ui.WindowPosX), ReadVar(V.Core.Ui.WindowPosY), ReadVar(V.Core.Ui.WindowWidth), ReadVar(V.Core.Ui.WindowHeight));
        var nobodyHasChosen = new Rectangle(V.Core.Ui.WindowPosX.DefaultValue, V.Core.Ui.WindowPosY.DefaultValue, V.Core.Ui.WindowWidth.DefaultValue, V.Core.Ui.WindowHeight.DefaultValue);
        var (place, fillsScreen) = saved == nobodyHasChosen && screens.Count > 0
            ? (InTheMiddle(screens[0], LargestOn(screens[0])), false) // The first start
            : Fit(saved, screens);
        bool isMaximized = ReadVar(V.Core.Ui.WindowMaximized) || fillsScreen;
        var settings = Resolve<ISettings>();
        V.Core.Ui.WindowMaximized.Write(settings, isMaximized);
        Write(settings, place);
        return (place, ReadVar(V.Core.Ui.Fullscreen) ? WindowState.BorderlessFullScreen : isMaximized ? WindowState.Maximized : WindowState.Normal);
    }

    /// <summary>
    /// A window that nobody could reach comes back to the main screen. One that fills a screen was a maximised one, or the full screen: older versions saved their
    /// size as that of the window
    /// </summary>
    public static (Rectangle Place, bool FillsScreen) Fit(Rectangle place, IReadOnlyList<Rectangle> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        if (screens.Count == 0)
            return (place, false);

        var title = new Rectangle(place.X, place.Y - TitleHeight, place.Width, TitleHeight);
        var screen = screens.FirstOrDefault(x => Overlap(title, x) is { Width: >= Reachable, Height: >= TitleHeight / 2 });
        bool fills = screens.Any(x => place.Width >= x.Width && place.Height >= x.Height - 2 * TitleHeight);
        if (screen.Width > 0 && !fills)
            return (place, false);

        screen = screen.Width > 0 ? screen : screens[0];
        bool isTooLarge = fills || place.Width < Reachable || place.Height < Reachable || place.Width > screen.Width || place.Height + TitleHeight > screen.Height;
        return (InTheMiddle(screen, isTooLarge ? LargestOn(screen) : (place.Width, place.Height)), fills);
    }

    /// <summary>With some room around it</summary>
    static (int Width, int Height) LargestOn(Rectangle screen)
    {
        int scale = Math.Max(1, Math.Min(screen.Width * 8 / 10 / UiWidth, screen.Height * 8 / 10 / UiHeight));
        return (UiWidth * scale, UiHeight * scale);
    }

    static Rectangle InTheMiddle(Rectangle screen, (int Width, int Height) size) => new(
        screen.X + (screen.Width - size.Width) / 2,
        screen.Y + TitleHeight + (screen.Height - TitleHeight - size.Height) / 2,
        size.Width,
        size.Height);

    const int UiWidth = 360, UiHeight = 240; // The picture of the game is sharp in multiples of it

    static (int Width, int Height) Overlap(Rectangle a, Rectangle b) => (
        Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X),
        Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));
}
