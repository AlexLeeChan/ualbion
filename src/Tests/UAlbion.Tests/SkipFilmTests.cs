using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Visual;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Veldrid.Input;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// Any key and any click ends a film. Afterwards everything is as if it had run to its end, and the press has done nothing else
/// </summary>
[Collection(GameDataCollection.Name)]
public class SkipFilmTests
{
    sealed class FixedRandom(int number) : ServiceComponent<IRandom>, IRandom { public int Generate(int max) => number % max; }
    static T Field<T>(object from, string name) => (T)from.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(from);
    static IEnumerable<FlicAnimation> Animations(HeadlessGame game) => game.Exchange.AllSubscribers.OfType<FlicAnimation>().Distinct();

    /// <summary>Whether somebody is waiting for a film, by the keys that belong to it</summary>
    sealed class FilmListener : Component
    {
        int _depth;
        public bool IsRunning { get; private set; }
        public int Films { get; private set; }
        public FilmListener()
        {
            On<PushInputModeEvent>(e =>
            {
                _depth++;
                if (e.Mode != InputMode.Film) return;
                IsRunning = true;
                Films++;
            });
            On<PopInputModeEvent>(_ => { _depth--; IsRunning = false; });
        }

        public int Depth => _depth;
    }

    // ---------------------------------------------------------------------------------------------------------------- What a script goes on with

    public static TheoryData<int, string> Scenes()
    {
        var result = new TheoryData<int, string>();
        if (GameDataFactAttribute.BasePath == null || !Directory.Exists(Path.Combine(GameDataFactAttribute.BasePath, "ALBION")))
            return new() { { 0, "first" } };

        foreach (int script in FindScripts())
            foreach (var when in new[] { "first", "middle", "last" })
                result.Add(script, when);
        return result;
    }

    /// <summary>All that some map plays and that wait for an animation</summary>
    static List<int> FindScripts()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        return AssetMapping.Global.EnumerateAssetsOfType(AssetType.Script).Where(x => assets.LoadScript(x)?.Any(e => e is PlayAnimationEvent or PlayEvent) == true && MapOf(assets, x.Id) != null).Select(x => x.Id).ToList();
    }

    internal static MapId? MapOf(IAssetManager assets, int script)
    {
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
            if (assets.LoadMap(id) is BaseMapData map && map.Events.Any(x => x.Event is DoScriptEvent e && e.ScriptId.Id == script))
                return id;
        return null;
    }

    /// <summary>Plays the script, and writes down what the screen shows whenever an animation is over, and how the game is at the end</summary>
    static (List<string> Ends, string State, DateTime Time, int Seconds) Play(int script, string when)
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        if (MapOf(assets, script) is not { } map)
            return ([], "no map has it", default, 0);

        var (game, sound) = SoundTestGame.Start($"Map.{map.Id} 20 20", new FixedRandom(1)); // Who is there, and how loud, is chance
        var films = new FilmListener();
        game.Exchange.Attach(films);
        var ends = new List<string>();
        var task = game.Exchange.RaiseA(new DoScriptEvent(new ScriptId(AssetType.Script, script)), null);
        int total = 0, pictures = 0;
        for (; !task.IsCompleted && pictures < 30 * 600; pictures++)
        {
            var playing = Animations(game).FirstOrDefault(x => Field<Action>(x, "_continuation") != null);
            if (playing != null)
            {
                int left = Field<int>(playing, "_left");
                total = Math.Max(total, left);
                bool isTime = when switch { "first" => true, "middle" => left <= Math.Max(1, total / 2), "last" => left == 1, _ => false };
                if (isTime)
                    game.Exchange.Raise(new SkipFilmEvent(), null);
            }

            game.Run(1 / 31f);
            if (playing != null && Field<Action>(playing, "_continuation") == null)
            {
                total = 0;
                var player = Field<Formats.Assets.Flic.FlicPlayer>(playing, "_player");
                ends.Add($"{Field<VideoId>(playing, "_id")} {player.Count} {Hash(player.Pixels)} {Hash(player.Palette)} {Hash(game.Exchange.Resolve<IPaletteManager>().Day.Texture.GetLayerBuffer(0).GetRow(0).ToArray())}"); // The last one: those that the map has now
            }

            game.Exchange.Raise(new DismissMessageEvent(), null);
            game.Exchange.Raise(new RespondEvent(1), null);
        }

        Assert.True(task.IsCompleted, $"script {script} never ends");
        Assert.Equal(0, films.Depth);
        Assert.Empty(game.Observer.Errors);
        var state = game.State;
        var people = Enumerable.Range(0, state.Npcs.Count).Select(i => state.Npcs[i] == null ? "" : $"{i}{(state.IsNpcDisabled(MapId.None, (byte)i) ? "off" : "on")}");
        var current = game.Exchange.Resolve<IMapManager>().Current;
        return (ends, $"{current.MapId} {current.PartyPosition} {string.Join(",", game.Members)} {string.Join(" ", people)} | {string.Join(", ", game.Observer.Texts)} | {string.Join(", ", sound.Log)} | paused {sound.IsPaused} clock {game.Exchange.Resolve<IClock>().IsRunning} "
            + $"map {game.Exchange.Resolve<IVideoManager>().HidesMap} {game.Exchange.Resolve<IVideoManager>().IsMapFrozen} dark {game.Exchange.Resolve<IScreenFade>().IsDark} colours {game.Exchange.Resolve<IPaletteManager>().Day?.Name}", state.Time, pictures / 30);
    }

    static string Hash<T>(T[] data) where T : unmanaged => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan())))[..12];

    /// <summary>That is why nobody has to look at the colours of the pictures that are left out</summary>
    [GameDataFact]
    public void ColoursComeWithTheFirstPicture()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        for (int id = 1; id <= 19; id++)
        {
            var player = assets.LoadVideo(new VideoId(AssetType.Video, id)).Play();
            for (int i = 0; i < player.FrameCount; i++)
            {
                player.NextFrame();
                Assert.Equal(i == 0, player.PaletteChanged);
            }
        }
    }

    static readonly Dictionary<int, (List<string> Ends, string State, DateTime Time, int Seconds)> Whole = [];

    [GameDataTheory]
    [MemberData(nameof(Scenes))]
    public void TheStoryGoesOnAsIfItHadRun(int script, string when)
    {
        if (!Whole.TryGetValue(script, out var whole))
            Whole[script] = whole = Play(script, "never");
        Assert.True(whole.Ends.Count > 0, $"script {script}: {whole.State}");
        var skipped = Play(script, when);
        Assert.Equal(whole.Ends, skipped.Ends);
        Assert.Equal(whole.State, skipped.State);
        Assert.InRange((whole.Time - skipped.Time).Duration().TotalSeconds, 0, 7); // One tick of the clock of the game, which stands still during a film
        Assert.True(whole.Ends.Count == 0 || when == "last" || skipped.Seconds <= whole.Seconds, $"{whole.Seconds} s, skipped {skipped.Seconds} s");
    }

    // ---------------------------------------------------------------------------------------------------------------- The keys and the mouse

    static readonly Key[] Ending =
    [
        Key.A, Key.Z, Key.W, Key.Num1, Key.Num0, Key.Keypad5, Key.Up, Key.Down, Key.Left, Key.Right, Key.Return, Key.KeypadEnter, Key.Escape, Key.Space, Key.Tab, Key.Backspace,
        Key.Insert, Key.Delete, Key.PageUp, Key.PageDown, Key.Home, Key.End, Key.Period, Key.Slash, Key.KeypadPlus, Key.KeypadPeriod, Key.NonUsHash, Key.NonUsBackslash
    ];

    static readonly Key[] NotEnding =
    [
        Key.F1, Key.F2, Key.F8, Key.F12, Key.PrintScreen, Key.VolumeUp, Key.VolumeDown, Key.CapsLock, Key.ScrollLock, Key.NumLockClear, Key.LeftShift, Key.RightShift, Key.LeftControl,
        Key.RightControl, Key.LeftAlt, Key.RightAlt, Key.LeftGui, Key.RightGui, Key.Menu
    ];

    static (MouseGame Game, FilmListener Films, Func<bool> IsOver, Action Begin) Start(bool isInMenu)
    {
        var game = new MouseGame("Map.TorontoBegin 31 76");
        var films = new FilmListener();
        game.Exchange.Attach(films);
        if (isInMenu)
        {
            game.Exchange.Attach(new MainMenuLogic());
            game.Raise(new PushSceneEvent(SceneId.MainMenu));
            game.Exchange.Attach(new MainMenu());
            game.Frame();
        }

        bool isOver = true;
        void Begin()
        {
            isOver = false;
            game.Exchange.Attach(new Film(Base.Video.Intro, () => isOver = true, FilmPlayerTests.BuildFilm()));
            game.Frame();
            Assert.False(isOver);
        }

        game.Deeds.Clear();
        return (game, films, () => isOver, Begin);
    }

    static void Down(MouseGame game, Key key, ModifierKeys modifiers = ModifierKeys.None, bool isRepeat = false)
    {
        game.Raise(new KeyboardInputEvent { KeyEvents = [new KeyEvent(0, 0, true, isRepeat, key, default, modifiers)], InputEvents = [] });
        game.Frame();
    }

    static void Up(MouseGame game, Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        game.Raise(new KeyboardInputEvent { KeyEvents = [new KeyEvent(0, 0, false, false, key, default, modifiers)], InputEvents = [] });
        game.Frame();
    }

    [GameDataFact]
    public void AnyKeyEndsIt()
    {
        var (game, films, isOver, begin) = Start(false);
        foreach (var key in Ending)
        {
            begin();
            Down(game, key);
            Assert.False(isOver(), $"{key}: only when it is released");
            Up(game, key);
            Assert.True(isOver(), $"{key} does nothing");
            game.Frames(5);
            Assert.True(game.Deeds.Count == 0, $"{key}: {string.Join(", ", game.Deeds)}");
        }

        begin();
        foreach (var key in NotEnding)
        {
            Down(game, key);
            Up(game, key);
            Assert.False(isOver(), $"{key} ends it");
        }

        foreach (var (key, modifiers) in new[] { (Key.Return, ModifierKeys.LeftAlt), (Key.KeypadEnter, ModifierKeys.RightAlt), (Key.Tab, ModifierKeys.LeftAlt), (Key.Tab, ModifierKeys.RightAlt), (Key.M, ModifierKeys.LeftControl), (Key.S, ModifierKeys.LeftGui | ModifierKeys.LeftShift) })
        {
            Down(game, key, modifiers);
            Up(game, key, modifiers);
            Up(game, key); // Alt was released first
            Assert.False(isOver(), $"{modifiers} {key} ends it");
        }

        Down(game, Key.A, ModifierKeys.LeftShift);
        Up(game, Key.A, ModifierKeys.LeftShift);
        Assert.True(isOver());
        Assert.Equal(Ending.Length + 1, films.Films);
        Assert.Equal(0, films.Depth);
    }

    /// <summary>Whoever holds a key from before wants something else. And one press is for one film</summary>
    [GameDataFact]
    public void OnlyANewPressCounts()
    {
        var (game, _, isOver, begin) = Start(false);
        Down(game, Key.B);
        begin();
        for (int i = 0; i < 10; i++)
            Down(game, Key.B, isRepeat: true);
        Up(game, Key.B);
        Assert.False(isOver());
        Down(game, Key.B);
        Up(game, Key.B);
        Assert.True(isOver());

        // Pressed in one film that ends by itself, released in the next one
        begin();
        Down(game, Key.B);
        while (!isOver()) game.Frame();
        begin();
        Down(game, Key.B, isRepeat: true);
        Up(game, Key.B);
        Assert.False(isOver());

        // The same with the mouse
        game.Press();
        while (!isOver()) game.Frame();
        begin();
        game.Release();
        Assert.False(isOver());
        game.Click();
        Assert.True(isOver());
        begin();
        game.Frames(5);
        Assert.False(isOver());
    }

    [GameDataTheory]
    [InlineData(MouseButton.Left)]
    [InlineData(MouseButton.Right)]
    [InlineData(MouseButton.Middle)]
    [InlineData(MouseButton.Button1)]
    [InlineData(MouseButton.Button2)]
    public void AnyButtonEndsIt(MouseButton button)
    {
        var (game, films, isOver, begin) = Start(false);
        foreach (var place in new[] { (180, 100), (18, 215), (300, 100) })
        {
            begin();
            game.Point(place);
            game.Press(button);
            Assert.False(isOver());
            game.Release(button);
            Assert.True(isOver());
            game.Frames(20);
            Assert.True(game.Deeds.Count == 0 && !game.IsMenuOpen, $"{place}: {string.Join(", ", game.Deeds)}");
            Assert.Equal(SceneId.World2D, game.Game.Scene);
        }

        // The click that brings the window to the front is only for the window
        begin();
        game.Raise(new FocusGainedEvent());
        game.Click(button);
        Assert.False(isOver());
        game.Frames(12);
        game.Click(button);
        Assert.True(isOver());
        Assert.Equal(0, films.Depth);
    }

    /// <summary>"New game" is behind the film, and the pointer is on it</summary>
    [GameDataFact]
    public void NothingBehindItGetsThePress()
    {
        var (game, _, isOver, begin) = Start(true);
        var menu = game.Exchange.AllSubscribers.OfType<MainMenu>().Distinct().Last();
        var buttons = ConversationPlayer.Descendants(menu).OfType<Button>().ToList();
        Assert.True(buttons.Count > 4);
        var places = buttons.Select(x => game.Find(y => y == x)).ToList();
        foreach (var place in places)
        {
            game.Point(place);
            begin();
            game.Point(place);
            game.Click();
            Assert.True(isOver());
            game.Frames(5);
            IsAsBefore($"click at {place}");
        }

        foreach (var key in Ending)
        {
            begin();
            Down(game, key);
            Up(game, key);
            Assert.True(isOver());
            game.Frames(5);
            IsAsBefore($"{key}");
        }

        void IsAsBefore(string what)
        {
            var open = game.Exchange.AllSubscribers.OfType<Dialog>().Distinct().Where(x => x is not MainMenu and not UAlbion.Game.Gui.Status.StatusBar && (x != game.Menu || game.IsMenuOpen)).ToList();
            Assert.True(open.Count == 0 && menu.IsSubscribed && game.Game.Scene == SceneId.MainMenu, $"{what}: {string.Join(", ", open)}");
        }
    }

    /// <summary>The arrows and W, A, S, D lead the party. Pressed in the last moment of a film they lead nobody until they are pressed again</summary>
    [GameDataFact]
    public void NobodyWalksBecauseOfIt()
    {
        var (game, _, isOver, begin) = Start(false);
        begin();
        Down(game, Key.D);
        while (!isOver()) game.Frame();
        for (int i = 0; i < 10; i++)
        {
            Down(game, Key.D, isRepeat: true);
            game.Raise(new KeyboardInputEvent { KeyEvents = [], InputEvents = [] });
        }

        Assert.Empty(game.Deeds);
        Up(game, Key.D);
        Down(game, Key.D);
        Assert.NotEmpty(game.Deeds);
    }

    /// <summary>In its very first picture, before it, in the last one, and twice at once</summary>
    [GameDataTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(59)]
    [InlineData(60)]
    [InlineData(61)]
    public void AtAnyTime(int pictures)
    {
        var (game, sound) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        var films = new FilmListener();
        game.Exchange.Attach(films);
        int ends = 0;
        game.Exchange.Attach(new Film(Base.Video.Intro, () => ends++, FilmPlayerTests.BuildFilm()));
        for (int i = 0; i < pictures; i++)
            game.Run(1 / 31f);
        game.Exchange.Raise(new SkipFilmEvent(), null);
        game.Exchange.Raise(new SkipFilmEvent(), null);
        game.Run(0.5f);
        Assert.Equal((1, 0, false), (ends, films.Depth, sound.IsPaused));
        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>After a defeat there is the text, and one press doesn't take that away as well</summary>
    [GameDataFact]
    public void TheDefeatHasStillItsText()
    {
        var (game, _, _, _) = Start(false);
        game.Raise(new GameOverEvent());
        for (int i = 0; i < 300 && !game.Exchange.AllSubscribers.OfType<FlicAnimation>().Any(); i++)
            game.Frame();
        Down(game, Key.Space);
        Up(game, Key.Space);
        game.Frames(10);
        Assert.Contains(game.Exchange.AllSubscribers, x => x is TextDialog);
        Assert.NotEqual(SceneId.MainMenu, game.Game.Scene);
        Down(game, Key.Space);
        Up(game, Key.Space);
        game.Frames(10);
        Assert.Equal(SceneId.MainMenu, game.Game.Scene);
    }
}
