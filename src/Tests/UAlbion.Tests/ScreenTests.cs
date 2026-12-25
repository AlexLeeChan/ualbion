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

/// <summary>Full screen or window: the keys, the entry in the options, what is remembered, and how large everything is. Without a window</summary>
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

    // How large everything is

    public static TheoryData<int, int> Sizes => new()
    {
        { 1920, 1080 }, { 2560, 1440 }, { 3840, 2160 }, { 1366, 768 }, { 1280, 1024 }, { 1920, 1200 }, { 3440, 1440 }, { 2560, 1080 }, { 1024, 768 },
        { 1920, 1009 }, { 720, 480 }, { 1080, 720 }, { 1440, 960 }, { 1283, 777 }, { 500, 300 }, { 300, 200 }
    };

    static GameWindow Open(int width, int height)
    {
        var window = new GameWindow(1, 1, 360, 240);
        new EventExchange().Attach(window);
        window.ResizeWindow(width, height);
        return window;
    }

    /// <summary>The interface has the whole height, or the whole width of a narrow screen, and is not distorted. Within the picture it is in a whole multiple</summary>
    [Theory]
    [MemberData(nameof(Sizes))]
    public void TheInterfaceFillsTheScreen(int width, int height)
    {
        var window = Open(width, height);
        Vector2 toWindow(Vector2 ui) => window.NormToPixel(window.UiToNorm(ui)) / window.PictureScale;
        Vector2 toUi(Vector2 pixel) => window.PixelToUi(pixel * window.PictureScale);

        var size = toWindow(new Vector2(360, 240)) - toWindow(Vector2.Zero);
        float scale = MathF.Min(width / 360f, height / 240f);
        Assert.InRange(size.X, 360 * scale - 1.6f, 360 * scale + 1);
        Assert.InRange(size.Y, 240 * scale - 1.1f, 240 * scale + 1);
        Assert.InRange(window.PictureScale.X / window.PictureScale.Y, 0.998f, 1.002f);
        Assert.True(window.PixelWidth >= width && window.PixelHeight >= height); // Nothing is drawn coarser than the window

        Assert.True(window.PictureScale == Vector2.One || window.PictureScale.X >= 1.99f, $"{window.PictureScale}");

        // In the middle, with the status bar at the lower edge
        Assert.InRange(toWindow(new Vector2(180, 240)).X, width / 2f - 1, width / 2f + 1);
        Assert.InRange(toWindow(new Vector2(180, 240)).Y, height - 1, height + 1);

        // Whatever one points at is what one sees there: there and back, in the corners of the screen as well
        foreach (var pixel in (Vector2[])[new(0, 0), new(width - 1, 0), new(0, height - 1), new(width - 1, height - 1), new(width / 2, height / 2), new(width / 3, height * 4 / 5)])
        {
            Assert.InRange((toWindow(toUi(pixel)) - pixel).Length(), 0, 0.02f);
            var picture = pixel * window.PictureScale;
            Assert.InRange(picture.X, 0, window.PixelWidth);
            Assert.InRange(picture.Y, 0, window.PixelHeight);
        }

        foreach (var ui in (Vector2[])[new(0, 0), new(359, 0), new(0, 239), new(359, 239), new(180, 192)])
            Assert.InRange((toUi(toWindow(ui)) - ui).Length(), 0, 0.02f);

        // Every pixel of the original covers equally many of the picture
        for (int i = 0; i < 360; i++)
            Assert.Equal(window.GuiScale, window.UiToPixel(new Rectangle(i, 0, 1, 1)).Width);
    }

    /// <summary>The mouse of Windows hits what is seen there, up to the corners of the screen</summary>
    [Theory]
    [MemberData(nameof(Sizes))]
    public void TheMouseHitsWhatIsSeen(int width, int height)
    {
        var window = Open(width, height);
        var exchange = new EventExchange();
        Vector2? ui = null;
        exchange.Register<IGameWindow>(window);
        exchange.Attach(new InputRouter()).Attach(new AdHocComponent("mouse", x => x.On<MouseInputEvent>(e => ui = window.PixelToUi(e.MousePosition))));
        float scale = MathF.Min(width / 360f, height / 240f);
        float left = (width - 360 * scale) / 2, top = height - 240 * scale;
        foreach (var (x, y) in ((int, int)[])[(0, 0), (width - 1, 0), (0, height - 1), (width - 1, height - 1), (width / 2, height / 2), (width / 3, height * 4 / 5)])
        {
            exchange.Raise(new InputEvent { Snapshot = new InputSnapshot { MousePosition = new Vector2(x, y) } }, null);
            Assert.InRange((ui.Value - new Vector2((x - left) / scale, (y - top) / scale)).Length(), 0, 0.6f / scale + 0.35f);
        }
    }

    /// <summary>
    /// How large the map is seen is the choice of the player. It may not depend on how large the picture is drawn, and it has to be a whole multiple there.
    /// Scenes have the size of the interface
    /// </summary>
    [GameDataTheory]
    [InlineData(1440, 960, 2, 2f, 4f)]
    [InlineData(1920, 1080, 4, 2f, 4.5f)]
    [InlineData(1920, 1009, 4, 1.87f, 4.204f)]
    [InlineData(1366, 768, 4, 1.83f, 3.2f)]
    public void TheMapKeepsItsSize(int width, int height, int drawn, float seen, float scene)
    {
        ((GameWindow)Game.Exchange.Resolve<IGameWindow>()).ResizeWindow(width, height);
        Game.Do("new_game Map.TorontoBegin 31 76");
        Game.Run(0.2f);
        var window = Game.Exchange.Resolve<IGameWindow>();
        var camera = Game.Exchange.Resolve<UAlbion.Game.State.ISceneManager>().ActiveScene.Camera;
        Assert.Equal(drawn, camera.Magnification);
        Assert.InRange(camera.Magnification / window.PictureScale.X, seen - 0.01f, seen + 0.01f);
        Raise(new SceneViewEvent());
        Assert.Equal(window.GuiScale, camera.Magnification, 0.001f);
        Assert.InRange(camera.Magnification / window.PictureScale.X, scene - 0.01f, scene + 0.01f);
        Raise(new CameraMagnificationEvent(3));
        Assert.Equal(3 * drawn / 2, camera.Magnification);
    }

    /// <summary>Without a fraction nothing is resampled at all</summary>
    [Theory]
    [InlineData(1440, 960, 4)]
    [InlineData(1920, 1200, 5)]
    [InlineData(2560, 1440, 6)]
    [InlineData(3840, 2160, 9)]
    [InlineData(1920, 1080, 9)]
    [InlineData(1441, 961, 4)]
    [InlineData(1366, 768, 7)]
    public void WholeMultiplesStayAsTheyAre(int width, int height, int scale)
    {
        var window = Open(width, height);
        Assert.Equal(scale, window.GuiScale);
        Assert.Equal(height % 240 < 2, window.PictureScale == Vector2.One);
    }
}
