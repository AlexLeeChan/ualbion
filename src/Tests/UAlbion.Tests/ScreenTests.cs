using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Formats.Config;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Input;
using UAlbion.Game.Veldrid.Input;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Full screen or window: the keys, the entry in the options, what is remembered. Without a window</summary>
[Collection(GameDataCollection.Name)]
public sealed class ScreenTests : IDisposable
{
    HeadlessGame _started;
    HeadlessGame Game => _started ??= new(true); // Some of these tests don't need the data of the game

    public void Dispose() // The change is saved at once, other tests want the usual settings
    {
        if (_started != null && Directory.Exists(HeadlessGame.SettingsDir))
            File.Delete(Path.Combine(HeadlessGame.SettingsDir, "settings.json"));
    }

    static readonly Rectangle Screen = new(0, 0, 1920, 1080);
    static readonly Rectangle Free = new(0, 0, 1920, 1032); // Without the task bar
    static readonly Rectangle Place = new(200, 150, 1080, 720);

    /// <summary>Behaves like Windows: the place of the window itself comes back after the full screen and after it was maximised</summary>
    sealed class TestWindow : IWindowControl
    {
        readonly WindowMode _mode;
        Rectangle _normal;
        bool _isFullscreen, _isMinimized;
        public int Changes { get; private set; }
        public bool IsMaximized { get; private set; }

        public TestWindow(WindowMode mode, params Rectangle[] screens)
        {
            _mode = mode;
            (_normal, var state) = mode.GetStart(screens);
            _isFullscreen = state == WindowState.BorderlessFullScreen;
            IsMaximized = state == WindowState.Maximized;
            mode.Window = this;
        }

        public bool IsFullscreen { get => _isFullscreen; set { (_isFullscreen, IsMaximized) = (value, false); Changes++; _mode.Remember(); } }
        public bool IsMinimized { get => _isMinimized; set { _isMinimized = value; _mode.Remember(); } }
        public Rectangle Place => _isMinimized ? new(-32000, -32000, 160, 28) : _isFullscreen ? Screen : IsMaximized ? new Rectangle(0, 23, 1920, 1009) : _normal;
        public void Maximize() { IsMaximized = true; _mode.Remember(); }
        public void Restore() { IsMaximized = false; _mode.Remember(); }
        public void Move(Rectangle place) { _normal = place; _mode.Remember(); }
    }

    readonly List<bool> _changes = [];
    ISettings Settings => Game.Exchange.Resolve<ISettings>();
    void Raise(IEvent e) => Game.Exchange.Raise(e, null);
    static CoreVars.UiVars Vars => CoreVars.Instance.Ui;

    TestWindow Start(params Rectangle[] screens)
    {
        var mode = new WindowMode();
        Game.Exchange.Attach(mode);
        Game.Exchange.Attach(new AdHocComponent("changes", x => x.On<FullscreenChangedEvent>(e => _changes.Add(e.IsFullscreen))));
        return new TestWindow(mode, screens.Length > 0 ? screens : [Free]);
    }

    void Save(Rectangle place, bool isMaximized = false, bool isFullscreen = false)
    {
        Vars.WindowPosX.Write(Settings, place.X);
        Vars.WindowPosY.Write(Settings, place.Y);
        Vars.WindowWidth.Write(Settings, place.Width);
        Vars.WindowHeight.Write(Settings, place.Height);
        Vars.WindowMaximized.Write(Settings, isMaximized);
        Vars.Fullscreen.Write(Settings, isFullscreen);
    }

    (Rectangle Place, bool IsMaximized, bool IsFullscreen) Saved => (
        new Rectangle(Vars.WindowPosX.Read(Settings), Vars.WindowPosY.Read(Settings), Vars.WindowWidth.Read(Settings), Vars.WindowHeight.Read(Settings)),
        Vars.WindowMaximized.Read(Settings), Vars.Fullscreen.Read(Settings));

    // The keys

    void BeginKeys(InputMode mode = InputMode.World2D)
    {
        Game.Exchange.Attach(new InputManager()).Attach(new InputBinder());
        Raise(new PushInputModeEvent(mode));
    }

    void Press(Key key, ModifierKeys modifiers, int repeats = 0)
    {
        for (int i = -1; i <= repeats; i++)
            Raise(new KeyboardInputEvent { KeyEvents = [new KeyEvent(0, 0, i < repeats, i >= 0, key, default, modifiers)], InputEvents = [] });
    }

    /// <summary>
    /// Whoever pressed Alt+Enter for longer than half a second got the full screen, the window, the full screen... with every repetition of the key, and in the end
    /// either of the two. The right Alt did nothing, and neither did AltGr, which is what it is on a Czech keyboard
    /// </summary>
    [GameDataTheory]
    [InlineData(ModifierKeys.LeftAlt)]
    [InlineData(ModifierKeys.RightAlt)]
    [InlineData(ModifierKeys.RightAlt | ModifierKeys.LeftControl)]
    [InlineData(ModifierKeys.LeftAlt | ModifierKeys.Num | ModifierKeys.Caps)]
    [InlineData(ModifierKeys.LeftAlt, InputMode.MainMenu)]
    [InlineData(ModifierKeys.LeftAlt, InputMode.Film)]
    [InlineData(ModifierKeys.LeftAlt, InputMode.Question)]
    [InlineData(ModifierKeys.LeftAlt, InputMode.Automap)]
    public void AltAndEnterChangeOnce(ModifierKeys modifiers, InputMode mode = InputMode.World2D)
    {
        var window = Start();
        BeginKeys(mode);
        foreach (int repeats in (int[])[0, 1, 30])
        {
            foreach (var key in (Key[])[Key.Return, Key.KeypadEnter])
            {
                bool before = window.IsFullscreen;
                Press(key, modifiers, repeats);
                Assert.Equal(!before, window.IsFullscreen);
                Assert.Equal(window.IsFullscreen, Saved.IsFullscreen);
            }
        }

        Assert.Equal(6, window.Changes);
    }

    /// <summary>The same for all other keys that need another one</summary>
    [GameDataFact]
    public void TheRightKeysAreAsGoodAsTheLeftOnes()
    {
        BeginKeys();
        var seen = new List<IEvent>();
        Game.Exchange.Attach(new AdHocComponent("seen", x => { x.On<MuteEvent>(seen.Add); x.On<EngineFlagEvent>(seen.Add); }));
        Press(Key.M, ModifierKeys.LeftControl);
        Press(Key.M, ModifierKeys.RightControl);
        Press(Key.L, ModifierKeys.LeftControl | ModifierKeys.RightShift);
        Press(Key.L, ModifierKeys.RightControl | ModifierKeys.LeftShift, 20);
        Assert.Equal(["mute", "mute"], seen.OfType<MuteEvent>().Select(x => x.ToString()));
        Assert.Equal(2, seen.OfType<EngineFlagEvent>().Count());
        Press(Key.M, ModifierKeys.None);
        Press(Key.M, ModifierKeys.LeftAlt);
        Assert.Equal(4, seen.Count);
    }

    /// <summary>Walking with a held key goes on, also with Shift</summary>
    [GameDataTheory]
    [InlineData(ModifierKeys.None, Key.Unknown)]
    [InlineData(ModifierKeys.LeftShift, Key.LeftShift)]
    [InlineData(ModifierKeys.RightShift, Key.RightShift)]
    public void AHeldKeyStillWalks(ModifierKeys modifiers, Key with)
    {
        int steps = 0;
        Game.Exchange.Attach(new AdHocComponent("steps", x => x.On<PartyMoveEvent>(_ => steps++)));
        BeginKeys();
        if (with != Key.Unknown)
            Raise(new KeyboardInputEvent { KeyEvents = [new KeyEvent(0, 0, true, false, with, default, modifiers)], InputEvents = [] });
        for (int i = 0; i < 10; i++)
            Raise(new KeyboardInputEvent { KeyEvents = [new KeyEvent(0, 0, true, i > 0, Key.W, default, modifiers)], InputEvents = [] });
        Assert.Equal(10, steps);
    }

    // What is remembered

    [GameDataFact]
    public void ThePlaceOfTheWindowIsNeverThatOfTheFullScreen()
    {
        Save(Place);
        var window = Start();
        Assert.Equal((Place, false, false), Saved);

        Raise(new ToggleFullscreenEvent());
        Assert.True(window.IsFullscreen);
        Assert.Equal((Place, false, true), Saved);
        window.IsMinimized = true;
        window.IsMinimized = false;
        Assert.Equal((Place, false, true), Saved);
        Raise(new ToggleFullscreenEvent());
        Assert.False(window.IsFullscreen);
        Assert.Equal((Place, false, false), Saved);

        var other = new Rectangle(-1500, 300, 720, 480);
        window.Move(other);
        window.Maximize();
        Assert.Equal((other, true, false), Saved);
        Raise(new SetFullscreenEvent(true));
        Raise(new SetFullscreenEvent(true));
        Assert.Equal((other, true, true), Saved);
        Raise(new SetFullscreenEvent(false));
        Assert.True(window.IsMaximized); // As it was before
        Assert.Equal((other, true, false), Saved);
        window.Restore();
        Assert.Equal((other, false, false), Saved);
        Assert.Equal([true, false, true, true, false], _changes);
    }

    [GameDataTheory]
    [InlineData(false, false, WindowState.Normal)]
    [InlineData(true, false, WindowState.Maximized)]
    [InlineData(false, true, WindowState.BorderlessFullScreen)]
    [InlineData(true, true, WindowState.BorderlessFullScreen)]
    public void ItBeginsAsItEnded(bool isMaximized, bool isFullscreen, WindowState expected)
    {
        Save(Place, isMaximized, isFullscreen);
        var mode = new WindowMode();
        Game.Exchange.Attach(mode);
        Assert.Equal((Place, expected), mode.GetStart([Free]));
        Assert.Equal((Place, isMaximized, isFullscreen), Saved);
    }

    [Fact]
    public void AWindowThatNobodyCanReachComesBack()
    {
        Rectangle left = new(-1920, 0, 1920, 1080), small = new(1920, 200, 1366, 728);
        Rectangle[] stays = [Place, new(0, 32, 720, 480), new(-600, 400, 720, 480), new(-1800, 100, 720, 480), new(2000, 300, 720, 480), new(1800, 900, 720, 480)];
        foreach (var place in stays)
            Assert.Equal((place, false), WindowMode.Fit(place, [Free, left, small]));

        // Without the other screens, above or below everything, only a corner of the title, with a size that is no size
        Rectangle[] lost = [new(-1800, 100, 720, 480), new(2000, 300, 720, 480), new(100, -400, 720, 480), new(100, 1200, 720, 480), new(-32000, -32000, 160, 28), new(1880, 100, 720, 480), new(5000, 5000, 0, 0), new(3000, 0, 9000, 200)];
        foreach (var place in lost)
        {
            var (found, _) = WindowMode.Fit(place, [Free]);
            Assert.True(found.X >= 0 && found.Y >= 30 && found.Right <= Free.Right && found.Bottom <= Free.Bottom && found is { Width: >= 160, Height: >= 28 }, $"{place} -> {found}");
            Assert.Equal(found, WindowMode.Fit(found, [Free]).Place);
        }

        // In older versions the size of the full screen and of a maximised window was saved as that of the window
        foreach (var place in (Rectangle[])[new(0, 23, 1920, 1009), new(0, 0, 1920, 1080), new(0, 32, 1920, 1080)])
        {
            var (found, fills) = WindowMode.Fit(place, [Free]);
            Assert.True(fills);
            Assert.Equal((1080, 720), (found.Width, found.Height));
        }

        Assert.Equal((Place, false), WindowMode.Fit(Place, [])); // Nobody knows
    }

    // The options

    sealed class OpenOptions : ModernOptionsMenu
    {
        public string Entry => Widgets.Select(x => x.Label).Single(x => x?.StartsWith("Display: ", StringComparison.Ordinal) == true);
        public void Press() => Widgets.Single(x => x.Label == Entry).Action();
    }

    [GameDataFact]
    public void TheEntryInTheOptionsAndTheKeysAreTheSame()
    {
        var window = Start();
        BeginKeys(InputMode.MainMenu);
        var menu = new OpenOptions();
        Game.Exchange.Attach(menu);
        Assert.Equal("Display: Window", menu.Entry);
        menu.Press();
        Assert.True(window.IsFullscreen);
        Assert.Equal("Display: Full screen", menu.Entry);
        Press(Key.Return, ModifierKeys.LeftAlt);
        Assert.False(window.IsFullscreen);
        Assert.Equal("Display: Window", menu.Entry);
        menu.Remove();

        var classic = new OptionsMenu();
        Game.Exchange.Attach(classic);
        string Pressed() => ConversationPlayer.Descendants(classic).OfType<Button>().Where(x => x.IsPressed)
            .SelectMany(x => ConversationPlayer.Descendants(x).OfType<UiTextBlock>()).Select(x => x.Block.Text).Single(x => x is "Window" or "Full screen");
        var size = classic.GetSize();
        Assert.InRange(size.Y, 50, 240);
        Assert.Equal("Window", Pressed());
        Raise(new ToggleFullscreenEvent());
        classic.GetSize();
        Assert.Equal("Full screen", Pressed());
    }
}
