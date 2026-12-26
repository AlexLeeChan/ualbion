using System;
using System.Collections.Generic;
using System.Globalization;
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
using UAlbion.Game.State;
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

    static bool OnDisk => System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(HeadlessGame.SettingsDir, "settings.json"))).RootElement.TryGetProperty("Core.UI.Fullscreen", out var x) && x.GetBoolean();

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
                Assert.Equal(window.IsFullscreen, OnDisk); // At once. Who knows how the game ends
            }
        }

        Assert.Equal(6, window.Changes);
    }

    /// <summary>
    /// While a text is typed no key does anything but write. AltGr+1 is a tilde on a Czech keyboard and set the language to English, as AltGr counts as Alt for
    /// the full screen. All bindings are tried with every way to press them, but for Alt+Enter and Alt+F4 with a real Alt, which are for the window. They
    /// don't end the text either.
    /// </summary>
    [GameDataFact]
    public void KeysOnlyWriteWhileATextIsTyped()
    {
        var log = new Listener();
        var exchange = new EventExchange(log);
        exchange.Register<Formats.IAssetManager>(Game.Exchange.Resolve<Formats.IAssetManager>());
        exchange.Attach(new InputManager()).Attach(new InputBinder()).Attach(new TextEntryInputMode());
        exchange.Attach(new AdHocComponent("steps", x => { x.On<PartyMoveEvent>(e => log.Seen.Add(e)); x.On<PartyMove3DEvent>(e => log.Seen.Add(e)); })); // These aren't logged
        string[] Type(Key key, ModifierKeys modifiers)
        {
            log.Seen.Clear();
            foreach (var (isDown, isRepeated) in ((bool, bool)[])[(true, false), (true, true), (false, false)])
                exchange.Raise(new KeyboardInputEvent { KeyEvents = [new KeyEvent(0, 0, isDown, isRepeated, key, default, modifiers)], InputEvents = [] }, null);
            return log.Seen.Where(x => x is not KeyboardInputEvent).Select(x => x.ToString()).ToArray();
        }

        const ModifierKeys altGr = ModifierKeys.LeftControl | ModifierKeys.RightAlt;
        ModifierKeys[] all =
        [
            ModifierKeys.None, ModifierKeys.LeftShift, ModifierKeys.LeftControl, ModifierKeys.RightControl, ModifierKeys.LeftAlt, ModifierKeys.RightAlt, altGr,
            ModifierKeys.LeftControl | ModifierKeys.LeftAlt, ModifierKeys.LeftControl | ModifierKeys.LeftShift, altGr | ModifierKeys.LeftShift
        ];

        var keys = Enum.GetValues<Key>().Distinct().Where(x => x != Key.Unknown).ToList();
        int Count() => keys.Sum(key => all.Count(m => Type(key, m).Length > 0));
        Assert.True(Count() > 40); // On the map
        Assert.Equal(["set_language \"ENGLISH\""], Type(KeyHelper.KeyForDigit(1), altGr));

        exchange.Raise(new PushInputModeEvent(InputMode.TextEntry), null);
        foreach (var key in keys)
        {
            foreach (var modifiers in all)
            {
                bool isAlt = modifiers is ModifierKeys.LeftAlt or ModifierKeys.RightAlt;
                string[] expected = key switch
                {
                    Key.F4 when isAlt => ["quit"],
                    Key.Return or Key.KeypadEnter when isAlt => ["e:toggle_fullscreen"],
                    Key.Backspace => [new TextEntryBackspaceEvent().ToString(), new TextEntryBackspaceEvent().ToString()],
                    Key.Escape => [new TextEntryAbortEvent().ToString(), new TextEntryAbortEvent().ToString()],
                    Key.Return => [new TextEntryCompleteEvent().ToString(), new TextEntryCompleteEvent().ToString()],
                    _ => []
                };

                var seen = Type(key, modifiers);
                Assert.True(expected.SequenceEqual(seen), $"{modifiers} + {key}: {string.Join("; ", seen)}");
            }
        }

        exchange.Raise(new PopInputModeEvent(), null);
        Assert.Equal(["set_language \"ENGLISH\""], Type(KeyHelper.KeyForDigit(1), ModifierKeys.LeftAlt));
    }

    sealed class Listener : ILogExchange
    {
        public List<IEvent> Seen { get; } = [];
        public void Attach(EventExchange exchange) { }
        public void Remove() { }
        public void Receive(IEvent e, object sender) => Seen.Add(e);
        public bool IsActive { get; set; }
        public bool IsSubscribed => true;
        public int ComponentId => -1;
        public void EnqueueEvent(IEvent e) { }
        public event EventHandler<LogEventArgs> Log { add { } remove { } }
    }

    /// <summary>[ and ] and the like go on while they are held, only those with Shift, Ctrl or Alt don't</summary>
    [GameDataFact]
    public void AHeldKeyRepeats()
    {
        int steps = 0;
        Game.Exchange.Attach(new AdHocComponent("steps", x => x.On<MagnifyEvent>(_ => steps++)));
        BeginKeys();
        Press(Key.RightBracket, ModifierKeys.None, 10);
        Assert.Equal(11, steps);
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
        window.IsMinimized = true;
        Assert.Equal((other, false, false), Saved);
        window.IsMinimized = false;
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

    /// <summary>It was a small window in the corner of the screen</summary>
    [GameDataTheory]
    [InlineData(1920, 1032, 420, 171, 1080, 720)]
    [InlineData(3840, 2112, 660, 231, 2520, 1680)]
    [InlineData(1366, 720, 323, 135, 720, 480)]
    public void TheFirstWindowIsInTheMiddle(int width, int height, int x, int y, int windowWidth, int windowHeight)
    {
        var mode = new WindowMode();
        Game.Exchange.Attach(mode);
        Assert.Equal((new Rectangle(x, y, windowWidth, windowHeight), WindowState.Normal), mode.GetStart([new Rectangle(0, 0, width, height)]));
        Assert.Equal((x, y), (Vars.WindowPosX.Read(Settings), Vars.WindowPosY.Read(Settings)));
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
        public string Find(string name) => Widgets.Select(x => x.Label).Single(x => x?.StartsWith(name + ": ", StringComparison.Ordinal) == true);
        public string Entry => Find("Display");
        public void Press(string name = "Display") => Widgets.Single(x => x.Label == Find(name)).Action();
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
        foreach (var (name, first, steps) in (ReadOnlySpan<(string, int, string[])>)[("Map size", 1, ["Small", "Medium", "As in the original"]), ("Size of people", 1, ["As in the original", "Larger", "Large"]), ("Turning speed", 0, ["Normal", "Faster", "Fastest"])])
        {
            for (int i = first; i < first + 4; i++)
            {
                Assert.Equal($"{name}: {steps[i % 3]}", menu.Find(name));
                Assert.Equal(i % 3, (name switch { "Map size" => V.User.Gameplay.MapSize, "Turning speed" => V.User.Gameplay.TurnSpeed, _ => V.User.Gameplay.PeopleSize }).Read(Settings));
                menu.Press(name);
            }
        }

        menu.Remove(); // Now the last one of each

        var classic = new OptionsMenu();
        Game.Exchange.Attach(classic);
        string[] Choices()
        {
            var size = classic.GetSize();
            Assert.InRange(size.Y, 50, 192); // Above the status bar
            Assert.InRange(size.X, 50, 360);
            return ConversationPlayer.Descendants(classic).OfType<UiTextBlock>().Select(x => x.Block.Text).Where(x => x.Contains(": ", StringComparison.Ordinal)).ToArray();
        }

        void Click(string text)
        {
            classic.GetSize();
            var button = ConversationPlayer.Descendants(classic).OfType<Button>().Single(x => ConversationPlayer.Descendants(x).OfType<UiTextBlock>().Any(y => y.Block.Text.StartsWith(text, StringComparison.Ordinal)));
            button.Receive(new HoverEvent(), null);
            button.Receive(new UiLeftClickEvent(), null);
            button.Receive(new UiLeftReleaseEvent(), null);
        }

        Assert.Equal(["Display: Window", "Map size: As in the original", "Size of people: Large", "Turning speed: Faster"], Choices());
        Raise(new ToggleFullscreenEvent());
        Assert.Equal("Display: Full screen", Choices()[0]);
        Click("Display");
        Assert.False(window.IsFullscreen);
        Click("Map size");
        Click("Size of people");
        Click("Size of people");
        Click("Turning speed");
        Assert.Equal(["Display: Window", "Map size: Small", "Size of people: Larger", "Turning speed: Fastest"], Choices());
        Assert.Equal(2, V.User.Gameplay.MapSize.Read(Settings)); // Like the volumes
        Click("OK");
        Assert.Equal((0, 1, 2), (V.User.Gameplay.MapSize.Read(Settings), V.User.Gameplay.PeopleSize.Read(Settings), V.User.Gameplay.TurnSpeed.Read(Settings)));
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

        Assert.True(window.PictureScale == Vector2.One || window.PictureScale.X >= (scale < 5 ? 1.99f : 1), $"{window.PictureScale}");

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

        // The game can put the pointer somewhere as well
        foreach (var picture in (Vector2[])[Vector2.Zero, window.Size, window.Size / 3])
            Assert.InRange((WindowHolder.ToWindow(picture, window) - new Vector2(picture.X / window.PixelWidth * width, picture.Y / window.PixelHeight * height)).Length(), 0, 0.01f);

        foreach (var ui in (Vector2[])[new(0, 0), new(359, 0), new(0, 239), new(359, 239), new(180, 192)])
            Assert.InRange((toUi(toWindow(ui)) - ui).Length(), 0, 0.02f);

        // Every pixel of the original covers equally many of the picture
        for (int i = 0; i < 360; i++)
            Assert.Equal(window.GuiScale, window.UiToPixel(new Rectangle(i, 0, 1, 1)).Width);
    }

    /// <summary>In windows of any size: 8.999999 is 9</summary>
    [Fact]
    public void NothingIsCutOff()
    {
        var window = Open(720, 480);
        for (int width = 720; width < 4000; width++)
        {
            window.Resize(width, width * 9 / 16);
            var scale = window.GuiScale;
            Assert.Equal((200 * scale, 77 * scale), (window.UiToPixel(new Rectangle(0, 0, 200, 77)).Width, window.UiToPixel(new Rectangle(0, 0, 200, 77)).Height));
        }
    }

    /// <summary>A maximised window with 4K was drawn with 8K</summary>
    [Fact]
    public void LargeScreensAreNotDrawnTwiceAsLarge()
    {
        foreach (var (width, height) in ((int, int)[])[(3840, 2050), (3840, 2160), (3840, 1600), (3440, 1370), (2560, 1370), (2560, 1080), (1920, 1080), (1800, 1199), (5120, 2800)])
        {
            var window = Open(width, height);
            Assert.InRange((long)window.PixelWidth * window.PixelHeight, (long)width * height, Math.Max(5120L * 2160, (long)width * height * 3 / 2));
        }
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
    /// How large the map is seen is the choice of the player. In the picture of the game it is always a whole multiple, however large that is drawn. Scenes have
    /// the size of the interface. In the small window with which the game begins there is only one that makes sense
    /// </summary>
    [GameDataTheory]
    [InlineData(720, 480, "2 2 2", "2 2 2")]
    [InlineData(1080, 720, "2 2 3", "2 2 3")]
    [InlineData(1440, 960, "2 3 4", "2 3 4")]
    [InlineData(1920, 1080, "4 6 9", "2 3 4.5")]
    [InlineData(1920, 1009, "4 6 9", "1.87 2.8 4.2")]
    [InlineData(1366, 768, "4 5 7", "1.83 2.29 3.2")]
    [InlineData(2560, 1440, "3 4 6", "3 4 6")]
    [InlineData(3840, 2160, "4 6 9", "4 6 9")]
    [InlineData(3840, 2050, "4 6 9", "3.8 5.69 8.54")]
    [InlineData(2560, 1370, "3 4 6", "2.85 3.81 5.71")]
    public void TheMapHasThreeSizes(int width, int height, string drawn, string seen)
    {
        ((GameWindow)Game.Exchange.Resolve<IGameWindow>()).ResizeWindow(width, height);
        Assert.Equal(1, V.User.Gameplay.MapSize.Read(Settings)); // The middle one, if nobody has chosen
        Game.Do("new_game Map.Nakiridaani 120 120"); // Far from the edges
        var window = Game.Exchange.Resolve<IGameWindow>();
        Vector2? middle = null;
        var camera = Game.Exchange.Resolve<ISceneManager>().ActiveScene.Camera;
        Vector2 OnScreen(float x, float y)
        {
            camera.Viewport = window.Size; // Otherwise done when something is drawn
            var norm = camera.ProjectWorldToNorm(new Vector3(x, y, 0));
            return window.NormToPixel(new Vector2(norm.X, norm.Y)) / window.PictureScale;
        }
        for (int size = 2; size >= 0; size--)
        {
            V.User.Gameplay.MapSize.Write(Settings, size);
            Game.Run(0.2f);
            Assert.Equal(float.Parse(drawn.Split(' ')[size], CultureInfo.InvariantCulture), camera.Magnification);
            Assert.Equal(float.Parse(seen.Split(' ')[size], CultureInfo.InvariantCulture), camera.Magnification / window.PictureScale.X, 0.01f);

            // And so it is on the screen, not only in the numbers: squares are square and as large as that
            var (corner, right, below) = (OnScreen(1900, 1900), OnScreen(1916, 1900), OnScreen(1900, 1916));
            Assert.Equal(16 * camera.Magnification / window.PictureScale.X, right.X - corner.X, 0.1f);
            Assert.Equal(16 * camera.Magnification / window.PictureScale.Y, Math.Abs(below.Y - corner.Y), 0.1f); // Which way is down depends on the card

            // The party stays where it was in the picture
            var seenMiddle = new Vector2(camera.Position.X, camera.Position.Y - 24 * window.GuiScale / camera.Magnification); // Above the status bar
            middle ??= seenMiddle;
            Assert.InRange(Vector2.Distance(middle.Value, seenMiddle), 0, 0.02f);
            Assert.InRange(seenMiddle.X, 120 * 16, 122 * 16);
        }

        // During a scene the choice only counts for afterwards
        Raise(new SceneViewEvent());
        Assert.Equal(window.GuiScale, camera.Magnification, 0.001f);
        V.User.Gameplay.MapSize.Write(Settings, 1);
        Game.Run(0.1f);
        Assert.Equal(window.GuiScale, camera.Magnification, 0.001f);
        Raise(new ScriptEndedEvent());
        Assert.Equal(float.Parse(drawn.Split(' ')[1], CultureInfo.InvariantCulture), camera.Magnification);
        Raise(new SceneViewEvent()); // And back, when nothing was changed
        Raise(new ScriptEndedEvent());
        Assert.Equal(float.Parse(drawn.Split(' ')[1], CultureInfo.InvariantCulture), camera.Magnification);

        // With the keys one can still look closer, until the window or the choice is another one
        Raise(new MagnifyEvent(1));
        Game.Run(0.1f);
        Assert.Equal(float.Parse(drawn.Split(' ')[1], CultureInfo.InvariantCulture) + window.Oversampling, camera.Magnification);
        V.User.Gameplay.MapSize.Write(Settings, 0);
        Game.Run(0.1f);
        Assert.Equal(float.Parse(drawn.Split(' ')[0], CultureInfo.InvariantCulture), camera.Magnification);
    }

    /// <summary>Near the edge of a map it depends on the size how far the camera goes. It is there at once, and doesn't travel there while one watches</summary>
    [GameDataFact]
    public void AtTheEdgeOfTheMapTheCameraIsThereAtOnce()
    {
        ((GameWindow)Game.Exchange.Resolve<IGameWindow>()).ResizeWindow(1920, 1080);
        Game.Do("new_game Map.Nakiridaani 8 8");
        Game.Run(0.2f);
        var camera = Game.Exchange.Resolve<ISceneManager>().ActiveScene.Camera;
        Vector2? last = null;
        foreach (int size in (int[])[2, 0, 1, 2])
        {
            V.User.Gameplay.MapSize.Write(Settings, size);
            Raise(new EngineUpdateEvent(0.001f)); // The next picture
            var atOnce = new Vector2(camera.Position.X, camera.Position.Y);
            Game.Run(3);
            Assert.InRange(Vector2.Distance(atOnce, new Vector2(camera.Position.X, camera.Position.Y)), 0, 0.02f);
            Assert.True(last == null || Vector2.Distance(last.Value, atOnce) > 5); // It is another place
            last = atOnce;
        }
    }

    /// <summary>The window becomes the full screen during a scene, or the other way round: the map stays as large as the interface, and is right again afterwards</summary>
    [GameDataFact]
    public void AnotherWindowDuringAScene()
    {
        var window = (GameWindow)Game.Exchange.Resolve<IGameWindow>();
        window.ResizeWindow(1440, 960);
        Game.Do("new_game Map.Nakiridaani 120 120");
        Game.Run(0.1f);
        var camera = Game.Exchange.Resolve<ISceneManager>().ActiveScene.Camera;
        Raise(new SceneViewEvent());
        foreach (var (width, height, drawn) in ((int, int, int)[])[(1920, 1080, 9), (1440, 960, 4), (1366, 768, 7), (1920, 1080, 9)])
        {
            window.ResizeWindow(width, height);
            Game.Run(0.1f);
            Assert.Equal(drawn, window.GuiScale);
            Assert.Equal(drawn, camera.Magnification, 0.001f);
        }

        Raise(new ScriptEndedEvent());
        Game.Run(0.1f);
        Assert.Equal(6, camera.Magnification);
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
