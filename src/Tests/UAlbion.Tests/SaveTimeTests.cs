using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Game;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>When a game was saved is beside its name in the lists</summary>
[Collection(GameDataCollection.Name)]
public class SaveTimeTests : IDisposable
{
    readonly string _folder = Path.Combine(HeadlessGame.SettingsDir, "saves-" + Guid.NewGuid().ToString("N"));
    readonly HeadlessGame _game = new();
    readonly IFileSystem _disk;

    public SaveTimeTests()
    {
        Directory.CreateDirectory(_folder);
        _disk = _game.Exchange.Resolve<IFileSystem>();
        _game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
        _game.Exchange.Resolve<IPathResolver>().RegisterPath("SAVES", _folder);
    }

    public void Dispose() => Directory.Delete(_folder, true);
    string Slot(int n) => Path.Combine(_folder, $"SAVE.{n:D3}");
    SavedGameInfo Load(int n) => SavedGameInfo.Load(_disk, Slot(n));

    void Save(int n, string name)
    {
        _game.Exchange.Raise(new SaveGameEvent((ushort)n, name), null);
        Assert.True(File.Exists(Slot(n)) && File.Exists(Slot(n) + ".time"));
    }

    [GameDataFact]
    public void TheTimeSurvivesCopying()
    {
        var before = DateTime.Now.AddSeconds(-2);
        Save(1, "Tom");
        var info = Load(1);
        Assert.Equal("Tom", info.Name);
        Assert.InRange(info.SavedAt.Value.DateTime, before, DateTime.Now);
        Assert.Equal(_game.State.Time, UAlbion.Formats.Assets.Save.SavedGame.Epoch + info.ElapsedTime.Value + TimeSpan.FromSeconds(_game.State.Time.Second), TimeSpan.FromSeconds(1));

        // Copying changes the time of the file
        var saved = new DateTimeOffset(2025, 3, 9, 7, 5, 0, TimeSpan.FromHours(1));
        SavedGameInfo.WriteTime(_disk, Slot(1), saved);
        File.SetLastWriteTime(Slot(1), new DateTime(2026, 1, 1));
        Assert.Equal(saved, Load(1).SavedAt);
        File.Copy(Slot(1), Slot(2));
        File.Copy(Slot(1) + ".time", Slot(2) + ".time");
        Assert.Equal(saved, Load(2).SavedAt);
    }

    /// <summary>The original, an older version of ours, or somebody who brings an old file back: they leave our file as it is, and it belongs to another game then</summary>
    [GameDataFact]
    public void TheTimeOfAnotherFileDoesNotCount()
    {
        Save(1, "ours");
        Save(2, "another one");
        var time = new DateTime(2024, 5, 6, 7, 8, 0);
        File.Copy(Slot(2), Slot(1), true);
        File.SetLastWriteTime(Slot(1), time);
        Assert.Equal(("another one", time), (Load(1).Name, Load(1).SavedAt.Value.DateTime));

        foreach (var broken in new[] { "", "nonsense", "2025-03-09T07:05:00+01:00", "yesterday " + File.ReadAllText(Slot(2) + ".time").Split(' ')[1] })
        {
            File.WriteAllText(Slot(1) + ".time", broken);
            Assert.Equal(time, Load(1).SavedAt.Value.DateTime);
        }

        File.Delete(Slot(1) + ".time");
        Assert.Equal(time, Load(1).SavedAt.Value.DateTime);
        File.WriteAllBytes(Slot(1), [1, 2, 3]);
        Assert.Null(Load(1).Name);
        Assert.NotNull(Load(1).SavedAt);
        Assert.Null(Load(3));
    }

    [GameDataFact]
    public void AsTheLanguageHasIt()
    {
        var info = new SavedGameInfo("", new DateTimeOffset(2026, 12, 6, 7, 8, 9, TimeSpan.FromHours(5)), null);
        string Tell(string language, int year)
        {
            _game.Exchange.Raise(new SetLanguageEvent(language), null);
            return info.DescribeTime(new DateTime(year, 12, 31), _game.Assets.LoadStringSafe(Base.UAlbionString.SaveTime), _game.Assets.LoadStringSafe(Base.UAlbionString.SaveTimeWithYear));
        }

        Assert.Equal(("6 Dec 07:08", "6 Dec 2026 07:08"), (Tell(Base.Language.English, 2026), Tell(Base.Language.English, 2027)));
        Assert.Equal(("6.12. 07:08", "6.12.2026 07:08"), (Tell(Base.Language.German, 2026), Tell(Base.Language.German, 2027)));
        Assert.Equal(("6/12 07:08", "6/12/2026 07:08"), (Tell(Base.Language.French, 2026), Tell(Base.Language.French, 2027)));
        Assert.Equal("2026-12-06 07:08", info.DescribeTime(DateTime.Now, "%", "%")); // A mistake in a translation
        Assert.Equal("", (info with { SavedAt = null }).DescribeTime(DateTime.Now, "d", "d"));
    }

    /// <summary>All ten pages in all languages: nothing overlaps, and the times are complete</summary>
    [GameDataFact]
    public void NamesMakeRoom()
    {
        Save(1, "x");
        string[] names = ["short", new string('W', 60), "a name that is just about as long as there is room for it", new string('i', 200)];
        for (int n = 2; n <= 99; n++)
            if (n % 10 != 4) // Some are empty
            {
                Save(n, names[n % 4]);
                SavedGameInfo.WriteTime(_disk, Slot(n), new DateTimeOffset(2000 + n % 30, 1 + n % 12, 1 + n % 28, n % 24, n % 60, 0, TimeSpan.Zero));
            }

        foreach (var language in _game.Exchange.Resolve<IModApplier>().AvailableLanguages.Select(x => x.Id))
            foreach (bool isSaving in new[] { false, true })
            {
                _game.Exchange.Raise(new SetLanguageEvent(language), null);
                var menu = new PickSaveSlotMenu(isSaving, Base.SystemText.MainMenu_SaveOnWhichPosition, 1);
                _game.Exchange.Attach(menu);
                for (int page = 0; page < 9; page++) // 89 saved games
                {
                    CheckPage(menu, page, isSaving, language);
                    var next = ConversationPlayer.Descendants(menu).OfType<Button>().Last();
                    foreach (var e in new Api.Eventing.IEvent[] { new Core.Events.HoverEvent(), new UiLeftClickEvent(), new UiLeftReleaseEvent() })
                        next.Receive(e, null);
                }

                menu.Remove();
            }
    }

    void CheckPage(PickSaveSlotMenu menu, int page, bool isSaving, string language)
    {
        var texts = _game.Exchange.Resolve<ITextManager>();
        var layout = _game.Exchange.Resolve<ILayoutManager>().GetLayout();
        Rectangle Place(IUiElement x) => layout.DepthFirstSearch(y => y.Element == x).Last().Extents;
        var frame = Place(menu);
        Assert.True(frame.Y >= 0 && frame.Bottom <= UiConstants.StatusBarExtents.Y, $"{language} {frame}");
        var rows = ConversationPlayer.Descendants(menu).OfType<HorizontalStacker>().Select(x => ConversationPlayer.Descendants(x).OfType<SimpleText>().ToList()).Where(x => x.Count == 2).ToList();
        var all = SavedGameList.Read(_disk, _game.Exchange.Resolve<IPathResolver>(), isSaving);
        var shown = all.Skip(page * 10).Take(10).ToList();
        var filled = shown.Select(x => (int)x.Place).ToList();
        Assert.Equal(filled.Count, rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var info = Load(filled[i]);
            var (name, time) = (rows[i][0].Text, rows[i][1].Text);
            if (info == null) // The new one
            {
                Assert.True(isSaving && page == 0 && i == 0 && time.Length == 0 && name.StartsWith(" 4    ", StringComparison.Ordinal), name);
                continue;
            }

            Assert.Equal(info.DescribeTime(DateTime.Now, _game.Assets.LoadStringSafe(Base.UAlbionString.SaveTime), _game.Assets.LoadStringSafe(Base.UAlbionString.SaveTimeWithYear)), time);
            Assert.StartsWith($"{filled[i],2}    ", name, StringComparison.Ordinal);
            var whole = $"{filled[i],2}    {info.Name}";
            Assert.True(name == whole || name.EndsWith('…') && whole.StartsWith(name[..^1], StringComparison.Ordinal), name);
            var (left, right) = (Place(rows[i][0]), Place(rows[i][1]));
            Assert.True(left.X + texts.Measure(new TextBlock(name)).X <= right.X, $"{language}: {name} | {time}");
            Assert.True(texts.Measure(new TextBlock(time)).X <= right.Width, $"{language}: {time}");
            Assert.True(right.Right <= frame.Right - 5 && right.Right == Place(rows[0][1]).Right);
        }

        Assert.Equal(shown.Count, ConversationPlayer.Descendants(menu).OfType<Button>().Count() - 2);
    }

    /// <summary>Which day it is in the game stands at the bottom, for the row that is chosen</summary>
    [GameDataFact]
    public void TheDayInTheGame()
    {
        _game.State.Receive(new SetTimeEvent { Time = UAlbion.Formats.Assets.Save.SavedGame.Epoch.AddDays(11).AddHours(9).AddMinutes(5) }, null);
        Save(1, "Tom");
        var menu = new PickSaveSlotMenu(false, Base.SystemText.MainMenu_WhichSavedGameDoYouWantToLoad, 1);
        _game.Exchange.Attach(menu);
        List<string> Shown() => ((IText)typeof(PickSaveSlotMenu).GetField("_hint", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(menu)!).GetBlocks().Select(x => x.Text).ToList();
        var row = ConversationPlayer.Descendants(menu).OfType<Button>().First();
        row.Receive(new Core.Events.HoverEvent(), null);
        _game.Exchange.Resolve<ILayoutManager>().GetLayout();
        Assert.True(Shown().Any(x => x.Contains("day 12, 9:05", StringComparison.Ordinal)), string.Join(" | ", Shown()));
        menu.Remove();
        menu = new PickSaveSlotMenu(true, Base.SystemText.MainMenu_SaveOnWhichPosition, 1); // A new one is the first row, and there is nothing to tell about it
        _game.Exchange.Attach(menu);
        Assert.Empty(Shown());
        _game.Exchange.Raise(new ScrollWindowEvent(1, 0), null);
        Assert.True(Shown().Any(x => x.Contains("day 12, 9:05", StringComparison.Ordinal)), string.Join(" | ", Shown()));
    }

    /// <summary>The clock showed the hour from before a rest, or that of another saved game, if the minute happened to be the same</summary>
    [GameDataFact]
    public void TheClockIsRightAfterAJump()
    {
        var clock = new UAlbion.Game.Gui.Status.ClockWidget();
        _game.Exchange.Attach(clock);
        _game.Exchange.Raise(new SetSpecialItemActiveEvent(Base.Item.Clock, true), null);
        string Read()
        {
            _game.Exchange.Raise(new Core.Events.PrepareFrameEvent(), null);
            var digits = ConversationPlayer.Descendants(clock).OfType<UiSpriteElement>().Skip(1).Select(x => x.Id.Id - ((SpriteId)Base.CoreGfx.ClockNum0).Id).ToList();
            return digits.Count == 4 ? $"{digits[0]}{digits[1]}:{digits[2]}{digits[3]}" : "none";
        }

        foreach (var (hour, minute) in new[] { (5, 33), (13, 33), (23, 59), (0, 0) })
        {
            _game.State.Receive(new SetTimeEvent { Time = UAlbion.Formats.Assets.Save.SavedGame.Epoch.AddDays(3).AddHours(hour).AddMinutes(minute) }, null);
            Assert.Equal($"{hour:D2}:{minute:D2}", Read());
        }
    }
}
