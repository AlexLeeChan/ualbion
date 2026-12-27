using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// The saved game of last time is always the first one. The number of a row isn't that of the place any more, so what is watched here is
/// above all that each row loads and overwrites what stands in it
/// </summary>
[Collection(GameDataCollection.Name)]
public sealed class SaveListTests : IDisposable
{
    static readonly DateTimeOffset Noon = new(2026, 12, 20, 12, 0, 0, TimeSpan.FromHours(1));
    readonly string _folder = Path.Combine(HeadlessGame.SettingsDir, "saves-" + Guid.NewGuid().ToString("N"));
    readonly MouseGame _game;
    readonly IFileSystem _disk;
    readonly IPathResolver _resolver;
    ushort? _closed;
    bool _isClosed;

    public SaveListTests()
    {
        Directory.CreateDirectory(_folder);
        _game = new MouseGame("Map.TorontoBegin 31 76");
        _disk = _game.Exchange.Resolve<IFileSystem>();
        _resolver = _game.Exchange.Resolve<IPathResolver>();
        _resolver.RegisterPath("SAVES", _folder);
        _game.Exchange.Attach(new MainMenuLogic());
    }

    public void Dispose() => Directory.Delete(_folder, true);
    string Slot(int n) => Path.Combine(_folder, $"SAVE.{n:D3}");

    void Save(int n, DateTimeOffset time, string name = null)
    {
        _game.Raise(new SaveGameEvent((ushort)n, name ?? $"Game {n}"));
        SavedGameInfo.WriteTime(_disk, Slot(n), time);
    }

    List<int> Places(bool isSaving) => SavedGameList.Read(_disk, _resolver, isSaving).Select(x => (int)x.Place).ToList();

    Component Open(bool isSaving, bool isModern = false)
    {
        (_closed, _isClosed) = (null, false);
        if (isModern)
        {
            var modern = new ModernSaveMenu(isSaving);
            modern.Closed += (_, place) => (_closed, _isClosed) = (place, true);
            _game.Exchange.Attach(modern);
            _game.Frame();
            return modern;
        }

        var menu = new PickSaveSlotMenu(isSaving, Base.SystemText.MainMenu_SaveOnWhichPosition, 1);
        menu.Closed += (_, place) => (_closed, _isClosed) = (place, true);
        _game.Exchange.Attach(menu);
        _game.Frame();
        return menu;
    }

    /// <summary>What the rows of the page say, and which of them is light</summary>
    static List<(string Text, bool IsChosen, Button Button)> Rows(Component menu) => ConversationPlayer.Descendants(menu).OfType<Button>()
        .Select(x => (Texts: ConversationPlayer.Descendants(x).OfType<SimpleText>().Select(y => y.Text).ToList(), Button: x))
        .Where(x => x.Texts.Count > 0 && x.Texts[0].Length > 3)
        .Select(x => (x.Texts[0], x.Button.Theme(Game.Gui.Controls.ButtonState.Normal).Background != null, x.Button)).ToList();

    static List<int> Numbers(Component menu) => Rows(menu).Select(x => int.Parse(x.Text[..2], System.Globalization.CultureInfo.InvariantCulture)).ToList();
    static int Light(Component menu) => Rows(menu).FindIndex(x => x.IsChosen);
    (int, int) PlaceOf(Button button) => _game.Find(x => x == button);
    Button Arrow(Component menu, string text) => ConversationPlayer.Descendants(menu).OfType<Button>().Single(x => ConversationPlayer.Descendants(x).OfType<SimpleText>().Any(y => y.Text == text));

    [GameDataFact]
    public void TheNewestOneIsFirst()
    {
        Assert.Equal([1], Places(true));
        Assert.Empty(Places(false));
        Save(1, Noon.AddMinutes(-5));
        Save(2, Noon);
        Save(4, Noon.AddDays(-400));
        Save(98, Noon.AddMinutes(-1), "Autosave");
        Save(99, Noon.AddMinutes(-9), "Quicksave");
        Save(7, new DateTimeOffset(2026, 12, 20, 11, 30, 0, TimeSpan.Zero)); // Half past twelve in our time: it counts when it was, and not what the clock on the wall said
        Assert.Equal([7, 2, 98, 1, 99, 4], Places(false));
        Assert.Equal([3, 7, 2, 98, 1, 99, 4], Places(true));

        // The same second: by place. Of the original there is only the time of the file
        Save(6, Noon);
        Save(5, Noon);
        File.Delete(Slot(4) + ".time");
        File.SetLastWriteTimeUtc(Slot(4), Noon.UtcDateTime.AddSeconds(0.7));
        Assert.Equal([7, 2, 4, 5, 6, 98, 1, 99], Places(false));
        File.WriteAllBytes(Slot(8), [1, 2, 3]); // Damaged, but it is there
        File.SetLastWriteTimeUtc(Slot(8), Noon.UtcDateTime.AddDays(1));
        Assert.Equal(8, Places(false)[0]);
    }

    /// <summary>97 places can be used one after the other, but not those for the automatic ones</summary>
    [GameDataFact]
    public void AllPlacesCanBeUsed()
    {
        for (int i = 1; i <= 97; i++)
        {
            Assert.Equal(i, Places(true)[0]);
            Save(i, Noon.AddMinutes(i));
        }

        Assert.Equal(Enumerable.Range(1, 97).Reverse(), Places(true)); // No new one any more: nobody is asked before 98 and 99 are written
        Save(98, Noon.AddMinutes(98));
        Save(99, Noon.AddMinutes(99));
        Assert.Equal(Enumerable.Range(1, 99).Reverse(), Places(true));
        var menu = Open(true);
        Assert.Equal(Enumerable.Range(90, 10).Reverse(), Numbers(menu));
        _game.Type(Key.End);
        Assert.Equal(Enumerable.Range(1, 9).Reverse(), Numbers(menu));
        _game.Type(Key.Return);
        Assert.Equal((ushort?)1, _closed);
    }

    /// <summary>The danger: each row on each page has to load what stands in it, with the mouse and with the keys</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryRowIsWhatItSays(bool isSaving)
    {
        // An order that has nothing to do with that of the places
        int[] places = Enumerable.Range(0, 34).Select(i => 1 + i * 37 % 97).ToArray();
        for (int i = 0; i < places.Length; i++)
            Save(places[i], Noon.AddHours(-i));

        var expected = isSaving ? places.Prepend(2).ToList() : places.ToList();
        Assert.DoesNotContain(2, places.Take(1)); // 1, 38, 75, 15, ...
        expected[0] = isSaving ? Enumerable.Range(1, 97).First(x => !places.Contains(x)) : expected[0];
        for (int row = 0; row < expected.Count; row++)
        {
            var menu = Open(isSaving);
            for (int i = 0; i < row; i++)
                _game.Type(Key.Down);
            Assert.Equal(row % 10, Light(menu));
            Assert.Equal(expected.Skip(row / 10 * 10).Take(10), Numbers(menu));
            var text = Rows(menu)[row % 10].Text;
            Assert.StartsWith($"{expected[row],2}    ", text, StringComparison.Ordinal);
            Assert.EndsWith(isSaving && row == 0 ? "New saved game" : $"Game {expected[row]}", text, StringComparison.Ordinal);
            _game.Type(Key.Return);
            Assert.True(_isClosed && _closed == expected[row], $"row {row}: {_closed}");

            if (row % 3 != 1)
                continue;

            menu = Open(isSaving);
            for (int i = 0; i < row / 10; i++)
            {
                _game.Point(PlaceOf(Arrow(menu, ">")));
                _game.Click();
            }

            _game.Point(PlaceOf(Rows(menu)[row % 10].Button));
            Assert.Equal(row % 10, Light(menu));
            _game.Click();
            Assert.True(_isClosed && _closed == expected[row], $"row {row} with the mouse: {_closed}");
        }
    }

    [GameDataFact]
    public void Keys()
    {
        for (int i = 1; i <= 34; i++)
            Save(i, Noon.AddHours(i));

        var menu = Open(false);
        (int, int) At() => (Numbers(menu)[Light(menu)], Light(menu));
        Assert.Equal((34, 0), At());
        foreach (var (key, expected) in new[] { (Key.Up, (34, 0)), (Key.Down, (33, 1)), (Key.PageDown, (23, 1)), (Key.PageDown, (13, 1)), (Key.PageDown, (3, 1)), (Key.PageDown, (1, 3)), (Key.Down, (1, 3)),
            (Key.Home, (34, 0)), (Key.End, (1, 3)), (Key.PageUp, (11, 3)), (Key.Up, (12, 2)), (Key.Num5, (12, 2)), (Key.Space, (12, 2)) })
        {
            _game.Type(key);
            Assert.True(At() == expected, $"{key}: {At()}");
        }

        Assert.False(_isClosed);
        _game.Type(Key.Escape);
        Assert.True(_isClosed && _closed == null);
    }

    /// <summary>The list opens under the mouse, that has just clicked on "Load". Enter means the newest one all the same, until the mouse moves</summary>
    [GameDataFact]
    public void AMouseThatOnlyLiesThereDoesNotCount()
    {
        for (int i = 1; i <= 12; i++)
            Save(i, Noon.AddHours(i));

        var menu = Open(false);
        var place = PlaceOf(Rows(menu)[6].Button);
        _game.Type(Key.Escape);
        _game.Point(place);
        menu = Open(false);
        _game.Frames(5);
        Assert.Equal(0, Light(menu));
        _game.Type(Key.PageDown); // Another page under the mouse
        _game.Frames(3);
        Assert.Equal((0, 2), (Light(menu), Rows(menu).Count));
        _game.Type(Key.Home);
        _game.Point((place.Item1 + 2, place.Item2)); // The same row, but now somebody wants something
        Assert.Equal(6, Light(menu));
        _game.Type(Key.Down); // And the last one counts
        _game.Frames(3);
        Assert.Equal(7, Light(menu));
        Assert.Equal(1, Rows(menu).Count(x => x.IsChosen));
        _game.Type(Key.Return);
        Assert.Equal((ushort?)5, _closed);
    }

    /// <summary>Ctrl+F5 works in the menu too. The saved game that was chosen stays so, wherever it is now</summary>
    [GameDataFact]
    public void SomethingIsSavedMeanwhile()
    {
        for (int i = 1; i <= 10; i++)
            Save(i, Noon.AddYears(-1).AddHours(i));

        var menu = Open(false);
        _game.Type(Key.Down);
        Assert.Equal(9, Numbers(menu)[Light(menu)]);
        _game.Type(Key.F5, ModifierKeys.LeftControl);
        Assert.True(File.Exists(Slot(99)));
        Assert.Equal([99, 10, 9, 8, 7, 6, 5, 4, 3, 2], Numbers(menu));
        Assert.Equal((2, 9), (Light(menu), Numbers(menu)[Light(menu)]));
        _game.Type(Key.Return);
        Assert.Equal((ushort?)9, _closed);

        menu = Open(true);
        _game.Raise(new SaveGameEvent(11, "somebody else")); // Its place is taken, so the next one is new
        _game.Frame();
        Assert.Equal((0, 12), (Light(menu), Numbers(menu)[0]));
        _game.Type(Key.Return);
        Assert.Equal((ushort?)12, _closed);
    }

    /// <summary>From the row to the file, through the menu: nothing is overwritten without the question, and the names stay with their places</summary>
    [GameDataFact]
    public void NothingIsOverwrittenUnasked()
    {
        Save(1, Noon, "first");
        Save(2, Noon.AddHours(1), "second");
        Save(98, Noon.AddHours(2), "Autosave");
        var logic = _game.Exchange.Resolve<IMainMenuLogic>();
        var before = new[] { 1, 2, 98 }.ToDictionary(x => x, x => File.ReadAllBytes(Slot(x)));

        var menu = Open(true);
        Assert.Equal([3, 98, 2, 1], Numbers(menu));
        _game.Type(Key.Down);
        _game.Type(Key.Down);
        _game.Type(Key.Return);
        Assert.Equal((ushort?)2, _closed);
        _ = logic.Save(_closed!.Value);
        _game.Frame();
        Assert.Single(_game.Exchange.AllSubscribers.OfType<YesNoMessageBox>().Distinct()); // "Do you really want to overwrite"
        _game.Raise(new RespondEvent(2));
        _game.Frames(3);
        Assert.All(before, x => Assert.Equal(x.Value, File.ReadAllBytes(Slot(x.Key))));

        // A new one: no question about that, but the name
        menu = Open(true);
        _game.Type(Key.Return);
        Assert.Equal((ushort?)3, _closed);
        _ = logic.Save(_closed!.Value);
        _game.Frame();
        Assert.Empty(_game.Exchange.AllSubscribers.OfType<YesNoMessageBox>());
        Assert.Single(_game.Exchange.AllSubscribers.OfType<TextPromptDialog>().Distinct());
        Assert.All(before, x => Assert.Equal(x.Value, File.ReadAllBytes(Slot(x.Key))));
    }

    /// <summary>"Continue" is the game on top of the list, also when somebody has copied the files and all have got another time</summary>
    [GameDataFact]
    public void ContinueIsTheFirstOne()
    {
        Save(3, Noon.AddHours(2));
        Save(5, Noon);
        File.SetLastWriteTime(Slot(5), DateTime.Now.AddDays(1));
        ushort? loaded = null;
        _game.Exchange.Attach(new AdHocComponent("loads", x => x.On<LoadGameEvent>(e => loaded = e.Id)));
        _ = _game.Exchange.Resolve<IMainMenuLogic>().ContinueLastGame();
        Assert.Equal((ushort?)3, loaded);
    }

    /// <summary>The list of what was switched off under the pointer doesn't grow while a window is open</summary>
    [GameDataFact]
    public void NothingGrowsWhileTheListIsOpen()
    {
        Save(1, Noon);
        var selection = _game.Exchange.Resolve<ISelectionManager>();
        var field = selection.GetType().GetField("_switchedOff", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        foreach (var open in new Func<Component>[] { () => Open(false), () => { var options = new OptionsMenu(); _game.Exchange.Attach(options); return options; } })
        {
            var menu = open();
            _game.Frames(20);
            int before = ((System.Collections.ICollection)field.GetValue(selection))!.Count;
            _game.Frames(200);
            Assert.True(((System.Collections.ICollection)field.GetValue(selection))!.Count <= before + 1, $"{before} > {((System.Collections.ICollection)field.GetValue(selection))!.Count}");
            menu.Remove();
        }
    }

    public static TheoryData<string> Damages => ["empty", "one byte", "a few bytes", "half", "the last byte", "other bytes"];

    void Damage(int n, string how)
    {
        var time = File.GetLastWriteTime(Slot(n));
        var bytes = File.ReadAllBytes(Slot(n));
        File.WriteAllBytes(Slot(n), how switch
        {
            "empty" => [],
            "one byte" => bytes[..1],
            "a few bytes" => bytes[..9],
            "half" => bytes[..(bytes.Length / 2)],
            "the last byte" => bytes[..^1],
            _ => Enumerable.Repeat((byte)0xEE, bytes.Length).ToArray()
        });
        File.Delete(Slot(n) + ".time");
        File.SetLastWriteTime(Slot(n), time);
    }

    /// <summary>At the start of the program, with the menu that is there then</summary>
    (MouseGame Game, List<ushort> Loads) StartProgram(bool isModern)
    {
        var game = new MouseGame("Map.TorontoBegin 31 76");
        game.Exchange.Resolve<IPathResolver>().RegisterPath("SAVES", _folder);
        var state = game.Game.State;
        typeof(GameState).GetProperty(nameof(GameState.Session))!.SetValue(state, 0);
        typeof(GameState).GetField("_isOver", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(state, true);
        game.Exchange.Attach(new MainMenuLogic());
        game.Raise(new SetSceneEvent(Game.Scenes.SceneId.MainMenu));
        if (!IsMenuThere(game)) game.Exchange.Attach(isModern ? new ModernMainMenu() : new MainMenu());
        var loads = new List<ushort>();
        game.Exchange.Attach(new AdHocComponent("loads", x => x.On<LoadGameEvent>(e => loads.Add(e.Id))));
        game.Frame();
        Assert.False(state.Loaded);
        Assert.True(IsMenuThere(game));
        return (game, loads);
    }

    static bool IsMenuThere(MouseGame game) => game.Exchange.AllSubscribers.Any(x => x is MainMenu or ModernMainMenu);
    static List<TextDialog> Texts(MouseGame game) => game.Exchange.AllSubscribers.OfType<TextDialog>().Distinct().ToList();

    static void PressContinue(MouseGame game)
    {
        var menu = game.Exchange.AllSubscribers.First(x => x is MainMenu or ModernMainMenu);
        var logic = game.Exchange.Resolve<IMainMenuLogic>();
        menu.GetType().GetMethod("Run", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(menu, [(Func<AlbionTask<bool>>)logic.ContinueLastGame]);
        game.Frames(3);
    }

    /// <summary>The newest one can't be read: that is told, and then it is the turn of the next one. There was an empty screen without anything to click on</summary>
    [GameDataTheory]
    [MemberData(nameof(Damages))]
    public void ContinueWithADamagedGame(string how)
    {
        Save(3, Noon.AddHours(2));
        Save(5, Noon.AddHours(1));
        Save(6, Noon);
        Damage(3, how);
        File.SetLastWriteTime(Slot(3), DateTime.Now.AddDays(1));
        Assert.Equal([3, 5, 6], Places(false));
        foreach (bool isModern in new[] { false, true })
        {
            var (game, loads) = StartProgram(isModern);
            var messages = new List<ShowMessageEvent>();
            game.Exchange.Attach(new AdHocComponent("messages", x => x.On<ShowMessageEvent>(messages.Add)));
            PressContinue(game);
            Assert.Empty(loads);
            Assert.Single(Texts(game));
            Assert.Contains(" 3 ", string.Concat(messages[0].Text.GetBlocks().Select(x => x.Text)), StringComparison.Ordinal);
            Assert.False(game.Game.State.Loaded);
            game.Raise(new DismissMessageEvent());
            game.Frames(20);
            Assert.Equal([(ushort)5], loads);
            Assert.True(game.Game.State.Loaded);
            Assert.Equal((Game.Scenes.SceneId.World2D, false), (game.Game.Scene, IsMenuThere(game)));
            Assert.Empty(Texts(game));
        }
    }

    [GameDataFact]
    public void ContinueWithNothingButDamagedGames()
    {
        Save(3, Noon.AddHours(2));
        Save(5, Noon);
        Damage(3, "half");
        Damage(5, "empty");
        foreach (bool isModern in new[] { false, true })
        {
            var (game, loads) = StartProgram(isModern);
            PressContinue(game);
            Assert.False(IsMenuThere(game));
            Assert.Single(Texts(game)); // One for all of them
            game.Raise(new DismissMessageEvent());
            game.Frames(3);
            Assert.Empty(loads);
            Assert.False(game.Game.State.Loaded);
            Assert.Empty(Texts(game));
            Assert.True(IsMenuThere(game));
        }
    }

    /// <summary>From the list as well, and in the middle of a game, which goes on</summary>
    [GameDataTheory]
    [MemberData(nameof(Damages))]
    public void LoadingADamagedGameTellsSo(string how)
    {
        Save(3, Noon);
        Damage(3, how);
        _game.Raise(new LoadGameEvent(3));
        _game.Frames(3);
        Assert.Single(Texts(_game));
        Assert.True(_game.Game.State.Loaded);
        _game.Raise(new DismissMessageEvent());
        _game.Frames(3);
        Assert.Empty(Texts(_game));
    }

    [GameDataTheory]
    [MemberData(nameof(Damages))]
    public void ADamagedGameCanBeOverwritten(string how)
    {
        Save(3, Noon);
        Damage(3, how);
        var saving = _game.Exchange.Resolve<IMainMenuLogic>().Save(3);
        _game.Frame();
        _game.Raise(new RespondEvent(1)); // Yes
        _game.Frame();
        Assert.Single(_game.Exchange.AllSubscribers.OfType<TextPromptDialog>().Distinct());
        foreach (var c in "ab".EnumerateRunes())
            _game.Raise(new TextEntryCharEvent(c));
        _game.Raise(new TextEntryCompleteEvent());
        _game.Frames(3);
        Assert.True(saving.IsCompleted && saving.GetResult());
        Assert.EndsWith("ab", SavedGameInfo.Load(_disk, Slot(3)).Name, StringComparison.Ordinal);
        Assert.NotNull(SavedGameInfo.Load(_disk, Slot(3)).ElapsedTime);
        _game.Raise(new LoadGameEvent(3));
        _game.Frames(3);
        Assert.Empty(Texts(_game));
    }

    /// <summary>The other menu has the same order, the same keys and pages</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheModernMenuToo(bool isSaving)
    {
        for (int i = 1; i <= 20; i++)
            Save(i * 3, Noon.AddHours(i));

        var expected = Places(isSaving);
        Assert.Equal(isSaving ? 21 : 20, expected.Count);
        for (int row = 0; row < expected.Count; row++)
        {
            Open(isSaving, true);
            for (int i = 0; i < row; i++)
                _game.Type(Key.Down);
            _game.Type(Key.Return);
            Assert.True(_isClosed && _closed == expected[row], $"row {row}: {_closed}");
        }

        Open(isSaving, true);
        _game.Type(Key.PageDown);
        _game.Type(Key.PageDown);
        _game.Type(Key.Return);
        Assert.Equal((ushort?)expected[14], _closed);

        // With the mouse, also on the second page
        for (int row = 0; row < 14; row++)
        {
            var menu = Open(isSaving, true);
            if (row >= 7) _game.Type(Key.PageDown);
            Draw(menu);
            var place = PlaceOfSlot(menu, row % 7);
            _game.Point((place.X + 3, place.Y)); // It has to move
            Draw(menu);
            _game.Point(place);
            Draw(menu);
            _game.Click();
            Assert.True(_isClosed && _closed == expected[row], $"row {row} with the mouse: {_closed}");
        }
    }

    void Draw(Component menu) { for (int i = 0; i < 2; i++) ((IUiElement)menu).Render(_game.Window is var w ? new Rectangle(0, 0, w.UiWidth, w.UiHeight) : default, 100, null); }

    (int X, int Y) PlaceOfSlot(Component menu, int n)
    {
        var slot = ((System.Collections.IList)menu.GetType().GetField("_slots", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(menu))![n]!;
        var member = slot.GetType().GetField("Rect") is { } f ? f.GetValue(slot) : slot.GetType().GetProperty("Rect")!.GetValue(slot);
        var r = (Rectangle)member!;
        var place = _game.Window.PixelToUi(new System.Numerics.Vector2(r.X + r.Width / 2f, r.Y + r.Height / 2f));
        return ((int)place.X, (int)place.Y);
    }

    /// <summary>The button is pressed on one row, something is saved, the rows move, and the button is released: that is none of them</summary>
    [GameDataFact]
    public void APressBeforeSomethingIsSavedDoesNotCountInTheModernMenu()
    {
        for (int i = 1; i <= 5; i++)
            Save(i, Noon.AddYears(-1).AddHours(i));

        var menu = Open(false, true);
        Draw(menu);
        var place = PlaceOfSlot(menu, 2);
        _game.Point((place.X + 3, place.Y));
        Draw(menu);
        _game.Point(place);
        _game.Press();
        _game.Raise(new SaveGameEvent(50, "somebody else"));
        Draw(menu);
        _game.Release();
        Assert.False(_isClosed, $"{_closed}");
        _game.Click();
        Assert.Equal((ushort?)4, _closed); // The row that is there now
    }

    /// <summary>Somebody moves with the keys and then clicks, without having moved the mouse: the row under the mouse counts, not the light one</summary>
    [GameDataFact]
    public void AClickMeansTheRowUnderTheMouse()
    {
        for (int i = 1; i <= 9; i++)
            Save(i, Noon.AddHours(i));

        var menu = Open(false);
        _game.Point(PlaceOf(Rows(menu)[5].Button));
        _game.Type(Key.Home);
        _game.Type(Key.Down);
        Assert.Equal(1, Light(menu));
        _game.Click();
        Assert.Equal((ushort?)4, _closed);
    }

    /// <summary>On the last Sunday of October the hour from two to three is there twice. The later one is the newest, whatever the clock on the wall says</summary>
    [GameDataFact]
    public void TheNightWhenTheClocksGoBack()
    {
        Save(1, new DateTimeOffset(2026, 10, 25, 2, 50, 0, TimeSpan.FromHours(2)), "summer");
        Save(2, new DateTimeOffset(2026, 10, 25, 2, 10, 0, TimeSpan.FromHours(1)), "winter");
        Assert.Equal([2, 1], Places(false));
        Assert.Equal(new[] { "02:10", "02:50" }, SavedGameList.Read(_disk, _resolver, false).Select(x => x.Info.DescribeTime(new DateTime(2026, 10, 25), "HH:mm", "yyyy")));

        // The same without our files: by the time that Windows keeps
        foreach (int n in new[] { 1, 2 }) File.Delete(Slot(n) + ".time");
        File.SetLastWriteTimeUtc(Slot(1), new DateTime(2026, 10, 25, 0, 50, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(Slot(2), new DateTime(2026, 10, 25, 1, 10, 0, DateTimeKind.Utc));
        Assert.Equal([2, 1], Places(false));
    }
}
