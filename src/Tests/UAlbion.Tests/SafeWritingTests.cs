using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Api;
using UAlbion.Config;
using Xunit;

namespace UAlbion.Tests;

/// <summary>A saved game was emptied and then written anew. If the program ended in that moment, neither the old one nor the new one was there</summary>
[Collection(GameDataCollection.Name)]
public sealed class SafeWritingTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), $"ualbion-safe-{Guid.NewGuid():N}");
    readonly FileSystem _disk;
    string File_ => Path.Combine(_folder, "SAVE.001");

    public SafeWritingTests()
    {
        Directory.CreateDirectory(_folder);
        _disk = new FileSystem(_folder);
        File.WriteAllBytes(File_, [1, 2, 3, 4, 5]);
    }

    public void Dispose()
    {
        HidingFileSystem.IsEmptied = null;
        Directory.Delete(_folder, true);
    }

    [Fact]
    public void TheNewOneTakesThePlaceOfTheOld()
    {
        _disk.WriteSafely("SAVE.001", [9, 8]);
        _disk.WriteSafely("SAVE.002", [7]); // Also if there was none
        Assert.Equal([9, 8], File.ReadAllBytes(File_));
        Assert.Equal(["SAVE.001", "SAVE.002"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order()); // And nothing beside them
    }

    /// <summary>Whoever looks at any moment sees one of the two, whole. That is what is left if the program ends then</summary>
    [Fact]
    public async Task ThereIsAlwaysAWholeOne()
    {
        byte[][] both = [Enumerable.Repeat((byte)1, 300_000).ToArray(), Enumerable.Repeat((byte)2, 200_000).ToArray()];
        File.WriteAllBytes(File_, both[0]);
        using var end = new CancellationTokenSource();
        int seen = 0;
        var watcher = Task.Run(() =>
        {
            while (!end.IsCancellationRequested)
            {
                byte[] now;
                try
                {
                    using var file = new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    now = new byte[file.Length];
                    file.ReadExactly(now);
                }
                catch (Exception e) when (e is UnauthorizedAccessException or FileNotFoundException) { continue; } // Just being exchanged

                Assert.True(now.AsSpan().SequenceEqual(both[0]) || now.AsSpan().SequenceEqual(both[1]), $"{now.Length} bytes");
                seen++;
                Thread.Sleep(4); // A scanner has other files too
            }
        });
        for (int i = 0; i < 150; i++) _disk.WriteSafely("SAVE.001", both[(i + 1) % 2]);
        await end.CancelAsync();
        await watcher;
        Assert.True(seen > 20, $"{seen}");
    }

    [Fact]
    public async Task AScannerThatHasItForAMomentIsWaitedFor()
    {
        var scanner = new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.Read);
        var writing = Task.Run(() => _disk.WriteSafely("SAVE.001", [9, 8]));
        await Task.Delay(100);
        Assert.False(writing.IsCompleted);
        scanner.Dispose();
        await writing;
        Assert.Equal([9, 8], File.ReadAllBytes(File_));
    }

    /// <summary>It can't be done: that is told, and the old one is as it was</summary>
    [Fact]
    public void IfItCannotBeDoneTheOldOneStays()
    {
        using (new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => _disk.WriteSafely("SAVE.001", [9, 8]));
        Assert.Equal([1, 2, 3, 4, 5], File.ReadAllBytes(File_));
        Assert.Single(Directory.GetFiles(_folder));
    }

    static byte[] Old => Enumerable.Repeat((byte)1, 90_000).ToArray();
    static byte[] New => Enumerable.Repeat((byte)2, 100_000).ToArray();
    static bool IsWhole(string path) => File.Exists(path) && File.ReadAllBytes(path) is var x && (x.AsSpan().SequenceEqual(Old) || x.AsSpan().SequenceEqual(New));

    /// <summary>Somebody lets nobody exchange it but would let others write, and then a part can't be written: the old one was emptied, the new one wasn't there, and the only whole copy was thrown away</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1_000)]
    [InlineData(95_000)]
    public void WhateverFailsAWholeOneIsLeft(long lockedFrom)
    {
        File.WriteAllBytes(File_, Old);
        using (var other = new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            other.Lock(lockedFrom, 1_000_000);
            Assert.ThrowsAny<IOException>(() => _disk.WriteSafely("SAVE.001", New));
        }

        Assert.True(IsWhole(File_ + ".whole") || !File.Exists(File_ + ".whole") && IsWhole(File_));
        _disk.WriteSafely("SAVE.001", New); // Later
        Assert.True(IsWhole(File_));
        Assert.Single(Directory.GetFiles(_folder));
    }

    /// <summary>The worst case: the new one is in its place, but can't be cut to its length, as another program has the file in its memory. Then neither of the two is whole there, and the copy is all there is</summary>
    [Fact]
    public void InTheMiddleOfWritingOverTheCopyIsAllThereIs()
    {
        File.WriteAllBytes(File_, New);
        using (var file = new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var map = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateFromFile(file, null, 0, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read, HandleInheritability.None, true))
        using (map.CreateViewAccessor(0, 0, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read))
            Assert.ThrowsAny<IOException>(() => _disk.WriteSafely("SAVE.001", Old)); // A shorter one
        Assert.False(IsWhole(File_));
        Assert.Equal(Old, File.ReadAllBytes(File_ + ".whole")); // Its name says what has happened
        Assert.False(File.Exists(File_ + ".new"));

        // The next writing brings it to safety before it does anything else. As long as that can't be done it does nothing
        var before = File.ReadAllBytes(File_);
        using (new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) Assert.ThrowsAny<IOException>(() => _disk.WriteSafely("SAVE.001", New));
        Assert.Equal(before, File.ReadAllBytes(File_));
        Assert.Equal(Old, File.ReadAllBytes(File_ + ".whole"));
        Assert.Equal(SafeWriting.Exchanged, _disk.WriteSafely("SAVE.001", New));
        Assert.Equal(New, File.ReadAllBytes(File_));
        Assert.Single(Directory.GetFiles(_folder));
    }

    /// <summary>Somebody has it all the time and lets others write: it is written over, and whoever saves is told so</summary>
    [Fact]
    public void ItIsWrittenOverIfThereIsNoOtherWay()
    {
        File.WriteAllBytes(File_, New);
        var time = System.Diagnostics.Stopwatch.StartNew();
        using (new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            Assert.Equal(SafeWriting.Direct, _disk.WriteSafely("SAVE.001", Old)); // A shorter one
        Assert.InRange(time.ElapsedMilliseconds, 900, 6_000); // About a second, the PC may be busy
        Assert.Equal(Old, File.ReadAllBytes(File_));
        Assert.Single(Directory.GetFiles(_folder));
        Assert.Equal(SafeWriting.Exchanged, _disk.WriteSafely("SAVE.001", New));
    }

    /// <summary>Also if he writes there himself, or lets nobody read</summary>
    [Theory]
    [InlineData(FileAccess.ReadWrite, FileShare.ReadWrite)]
    [InlineData(FileAccess.Read, FileShare.Write)]
    public void WhatHasBeenWrittenIsNotToldAsAFault(FileAccess access, FileShare others)
    {
        using (new FileStream(File_, FileMode.Open, access, others))
            Assert.Equal(SafeWriting.Direct, _disk.WriteSafely("SAVE.001", New));
        Assert.Equal(New, File.ReadAllBytes(File_));
        Assert.Single(Directory.GetFiles(_folder));
    }

    /// <summary>A leftover that nobody may write, or something else of that name, is no reason not to save</summary>
    [Theory]
    [InlineData("read-only")]
    [InlineData("in use")]
    [InlineData("a folder")]
    public void ALeftoverIsNotInTheWay(string what)
    {
        var copy = File_ + ".new";
        FileStream user = null;
        if (what == "a folder") Directory.CreateDirectory(copy);
        else File.WriteAllBytes(copy, [3]);
        if (what == "read-only") File.SetAttributes(copy, FileAttributes.ReadOnly);
        if (what == "in use") user = new FileStream(copy, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            Assert.Equal(SafeWriting.Exchanged, _disk.WriteSafely("SAVE.001", New));
            Assert.Equal(New, File.ReadAllBytes(File_));
            Assert.False(File.Exists(File_ + ".new2"));
        }
        finally
        {
            user?.Dispose();
            if (File.Exists(copy)) File.SetAttributes(copy, FileAttributes.Normal);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- The copy that is left

    MouseGame Start(string map = "Map.TorontoBegin 31 76")
    {
        File.Delete(File_);
        var game = new MouseGame(map);
        game.Exchange.Resolve<IPathResolver>().RegisterPath("SAVES", _folder);
        return game;
    }

    static void Save(MouseGame game, string name, ushort place = 1)
    {
        game.Exchange.Raise(new UAlbion.Game.Events.SaveGameEvent(place, name), null);
        game.Frames(2);
    }

    static string NameOf(string path) => UAlbion.Game.State.SavedGameInfo.Load(new FileSystem(Path.GetDirectoryName(path)), path)?.Name;
    static List<string> Told(MouseGame game) => game.Game.Observer.Seen.OfType<UAlbion.Game.Events.ShowMessageEvent>().Select(x => ((UAlbion.Formats.Ids.TextId?)x.TextId)?.ToString() ?? x.Text?.ToString()).ToList();

    /// <summary>The program was gone while a game was being saved. What is left of it is found again, wherever it is looked for</summary>
    [GameDataTheory]
    [InlineData("half", "load")]
    [InlineData("half", "continue")]
    [InlineData("half", "list")]
    [InlineData("empty", "load")]
    [InlineData("gone", "continue")]
    [InlineData("gone", "list")]
    public void TheCopyTakesThePlaceOfABrokenOne(string fault, string where)
    {
        var game = Start();
        Save(game, "Mine");
        var bytes = File.ReadAllBytes(File_);
        File.WriteAllBytes(File_ + ".new", bytes);
        if (fault == "gone") File.Delete(File_);
        else File.WriteAllBytes(File_, fault == "empty" ? [] : bytes[..(bytes.Length / 2)]);
        game.Game.Observer.Errors.Clear();
        game.Exchange.Attach(new UAlbion.Game.Gui.Menus.MainMenuLogic());
        switch (where)
        {
            case "load": game.Exchange.Raise(new UAlbion.Game.Events.LoadGameEvent(1), null); break;
            case "continue": _ = game.Exchange.Resolve<UAlbion.Game.Gui.Menus.IMainMenuLogic>().ContinueLastGame(); break;
            default: game.Exchange.Attach(new UAlbion.Game.Gui.Menus.PickSaveSlotMenu(false, (UAlbion.Formats.Ids.TextId)Base.SystemText.MainMenu_WhichSavedGameDoYouWantToLoad, 1)); break;
        }

        game.Frames(3);
        Assert.Equal(bytes, File.ReadAllBytes(File_));
        Assert.Equal("Mine", NameOf(File_));
        Assert.False(File.Exists(File_ + ".new"));
        Assert.DoesNotContain(Told(game), x => x.Contains("Damaged", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The saved game is whole, so a copy beside it is of no use, whatever is in it</summary>
    [GameDataTheory]
    [InlineData(true, -10)]
    [InlineData(true, 10)]
    [InlineData(false, -10)]
    public void AWholeSavedGameIsNeverReplacedByACopy(bool isCopyWhole, int minutes) // Also if the copy is older, or newer
    {
        var game = Start();
        Save(game, "Other");
        var other = File.ReadAllBytes(File_);
        Save(game, "Mine");
        var mine = File.ReadAllBytes(File_);
        File.WriteAllBytes(File_ + ".new", isCopyWhole ? other : other[..999]);
        File.SetLastWriteTimeUtc(File_ + ".new", File.GetLastWriteTimeUtc(File_).AddMinutes(minutes));
        game.Exchange.Raise(new UAlbion.Game.Events.LoadGameEvent(1), null);
        Assert.Equal(mine, File.ReadAllBytes(File_));
        Assert.False(File.Exists(File_ + ".new"));
    }

    /// <summary>Neither can be read: that is told as before, and nothing is thrown away</summary>
    [GameDataFact]
    public void TwoBrokenOnesStay()
    {
        var game = Start();
        File.WriteAllBytes(File_, [1, 2, 3]);
        File.WriteAllBytes(File_ + ".new", [4, 5]);
        game.Exchange.Raise(new UAlbion.Game.Events.LoadGameEvent(1), null);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(File_));
        Assert.Equal([4, 5], File.ReadAllBytes(File_ + ".new"));
        Assert.Single(game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>().Distinct());
    }

    /// <summary>The copy is all that is left of this place, and it can't take it now: the next saving mustn't cost it. The player is told, and the game goes on</summary>
    [GameDataFact]
    public void TheNextSavingDoesNotCostTheOnlyWholeOne()
    {
        var game = Start();
        Save(game, "Mine");
        var bytes = File.ReadAllBytes(File_);
        File.WriteAllBytes(File_ + ".new", bytes);
        File.WriteAllBytes(File_, bytes[..999]);
        using (new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Save(game, "Next");
            Assert.Equal(bytes, File.ReadAllBytes(File_ + ".new"));
            Assert.Single(game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>().Distinct());
        }

        game.Raise(new UAlbion.Game.Events.DismissMessageEvent());
        game.Frames(2);
        Save(game, "Next");
        Assert.Equal("Next", NameOf(File_));
        Assert.False(File.Exists(File_ + ".new"));
        Assert.Empty(game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>());
    }

    /// <summary>It had to be written over: the player hears of it. With the automatic saves only a line in the bar, that may be so on every map</summary>
    [GameDataTheory]
    [InlineData(1, true)]
    [InlineData(98, true)] // Quit in the menu
    [InlineData(98, false)]
    public void ThePlayerHearsThatSomebodyUsesTheFile(ushort place, bool isWindow)
    {
        var game = Start();
        var file = Path.Combine(_folder, $"SAVE.{place:D3}");
        Save(game, "Before", place);
        var lines = new List<string>();
        game.Exchange.Attach(new UAlbion.Api.Eventing.AdHocComponent("lines", x => x.On<UAlbion.Game.Events.DescriptionTextEvent>(e => lines.Add(string.Concat(e.Source.GetBlocks().Select(y => y.Text))))));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            game.Exchange.Raise(new UAlbion.Game.Events.SaveGameEvent(place, "After") { IsAutomatic = !isWindow }, null);
        game.Frames(2);
        Assert.Equal("After", NameOf(file));
        Assert.Equal(isWindow ? 1 : 0, game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>().Distinct().Count());
        Assert.Equal(isWindow ? 0 : 1, lines.Count(x => x.Contains("Another program", StringComparison.Ordinal)));
    }

    /// <summary>Whoever ends the program from the menu is told if the last moment couldn't be saved, each time, and is still there. If he wants to go all the same without playing on, he can</summary>
    [GameDataTheory]
    [InlineData("at once again")]
    [InlineData("plays on, it still fails")]
    [InlineData("plays on, it works again")]
    public void NobodyLeavesWithoutKnowing(string then)
    {
        var game = Start();
        bool hasQuit = false;
        game.Exchange.Attach(new UAlbion.Game.Gui.Menus.MainMenuLogic()).Attach(new UAlbion.Api.Eventing.AdHocComponent("quit", x => x.On<UAlbion.Core.Events.QuitEvent>(_ => hasQuit = true)));
        var logic = game.Exchange.Resolve<UAlbion.Game.Gui.Menus.IMainMenuLogic>();
        var state = game.Exchange.Resolve<UAlbion.Game.State.IGameState>();
        var file = Path.Combine(_folder, "SAVE.098");
        Save(game, "Before", 98);
        game.Frames(200); // The game has gone on
        int windows() => game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>().Distinct().Count();
        void quit() // As he does it: the menu, the question, yes
        {
            game.Raise(new UAlbion.Game.Events.PushSceneEvent(UAlbion.Game.Scenes.SceneId.MainMenu));
            game.Frames(10);
            _ = logic.Quit();
            game.Frames(30);
            game.Raise(new UAlbion.Game.Events.RespondEvent(1));
            game.Frames(3);
        }

        void close() { game.Raise(new UAlbion.Game.Events.DismissMessageEvent()); game.Frames(30); }
        var user = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            quit();
            Assert.Equal((false, 1), (hasQuit, windows()));
            close();
            Assert.Equal((false, 0), (hasQuit, windows()));
            int step = state.TickCount;
            if (then != "at once again")
            {
                game.Raise(new UAlbion.Game.Events.PopSceneEvent());
                game.Frames(200);
                Assert.True(state.TickCount > step);
            }
            else game.Frames(200); // The menu stands there for a while. That isn't playing
            if (then == "plays on, it works again") user.Dispose();

            quit();
            if (then == "plays on, it works again")
            {
                Assert.Equal((true, 0), (hasQuit, windows()));
                Assert.NotEqual("Before", NameOf(file));
                return;
            }

            Assert.Equal((false, 1), (hasQuit, windows())); // Told again
            close();
            Assert.Equal(then == "at once again", hasQuit);
            Assert.Equal("Before", NameOf(file));
        }
        finally { user.Dispose(); }
    }

    /// <summary>The automatic save fails on every map: a window the first time, then a line. When one has worked, it begins anew</summary>
    [GameDataFact]
    public void AutomaticSavesTellOnceInAWindow()
    {
        var game = Start();
        var file = Path.Combine(_folder, "SAVE.098");
        var lines = new List<string>();
        game.Exchange.Attach(new UAlbion.Api.Eventing.AdHocComponent("lines", x => x.On<UAlbion.Game.Events.DescriptionTextEvent>(e => lines.Add(string.Concat(e.Source?.GetBlocks().Select(y => y.Text) ?? [])))));
        (int, int) save()
        {
            lines.Clear();
            game.Exchange.Raise(new UAlbion.Game.Events.SaveGameEvent(98, "Autosave") { IsAutomatic = true }, null);
            game.Frames(2);
            var result = (game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>().Distinct().Count(), lines.Count(x => x.Contains("could not be saved", StringComparison.Ordinal)));
            game.Raise(new UAlbion.Game.Events.DismissMessageEvent());
            game.Frames(2);
            return result;
        }

        Assert.Equal((0, 0), save());
        for (int i = 0; i < 2; i++)
        {
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Equal((1, 0), save());
                Assert.Equal((0, 1), save());
                Assert.Equal((0, 1), save());
            }

            Assert.Equal((0, 0), save());
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- Every state of a saved game and its copies

    static byte[][] _games; // Three whole ones, each with its own name

    byte[][] Games()
    {
        if (_games != null) return _games;
        var game = Start();
        return _games = new[] { "Saved", "New", "Whole" }.Select(x => { Save(game, x); game.Frames(30); return File.ReadAllBytes(File_); }).ToArray();
    }

    public static TheoryData<string, string, string, string> States
    {
        get
        {
            var result = new TheoryData<string, string, string, string>();
            foreach (var (saved, beside, over, counts) in new[]
            {   // S         N         W         what counts
                ("whole",  "none",   "none",   "S"), ("whole",  "whole",  "none",   "S"), ("whole",  "broken", "none",   "S"),
                ("broken", "none",   "none",   "-"), ("broken", "whole",  "none",   "N"), ("broken", "broken", "none",   "-"),
                ("none",   "none",   "none",   "-"), ("none",   "whole",  "none",   "N"), ("none",   "broken", "none",   "-"),
                ("whole",  "none",   "whole",  "W"), ("whole",  "whole",  "whole",  "W"), ("whole",  "broken", "whole",  "W"),
                ("broken", "none",   "whole",  "W"), ("broken", "whole",  "whole",  "W"), ("broken", "broken", "whole",  "W"),
                ("none",   "none",   "whole",  "W"), ("none",   "whole",  "whole",  "W"), ("none",   "broken", "whole",  "W"),
                ("whole",  "none",   "broken", "S"), ("whole",  "whole",  "broken", "S"), ("whole",  "broken", "broken", "S"),
                ("broken", "none",   "broken", "-"), ("broken", "whole",  "broken", "N"), ("broken", "broken", "broken", "-"),
                ("none",   "none",   "broken", "-"), ("none",   "whole",  "broken", "N"), ("none",   "broken", "broken", "-")
            }) result.Add(saved, beside, over, counts);
            return result;
        }
    }

    Dictionary<string, byte[]> Everything() => Directory.GetFiles(_folder).ToDictionary(Path.GetFileName, File.ReadAllBytes);
    void Put(string path, byte[] whole, string state)
    {
        File.Delete(path);
        if (state != "none") File.WriteAllBytes(path, state == "whole" ? whole : whole[..(whole.Length / 3)]);
    }

    [GameDataTheory]
    [MemberData(nameof(States))]
    public void EveryState(string saved, string beside, string over, string counts)
    {
        var games = Games();
        var game = Start();
        var (disk, assets) = (game.Exchange.Resolve<IFileSystem>(), game.Exchange.Resolve<UAlbion.Formats.IAssetManager>());
        byte[] good = counts switch { "S" => games[0], "N" => games[1], "W" => games[2], _ => null };
        void put()
        {
            foreach (var x in Directory.GetFiles(_folder)) File.Delete(x);
            Put(File_, games[0], saved);
            Put(File_ + ".new", games[1], beside);
            Put(File_ + ".whole", games[2], over);
        }

        // Whoever looks for it
        put();
        var before = Everything();
        Assert.Equal(File_, UAlbion.Game.State.SavedGameInfo.Mend(disk, assets, File_, _ => { }));
        if (good == null) Assert.Equal(before, Everything()); // Nothing is thrown away
        else Assert.Equal(new Dictionary<string, byte[]> { ["SAVE.001"] = good }, Everything());

        // Somebody holds the saved game
        if (counts is "N" or "W" && saved != "none")
        {
            put();
            using (new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                Assert.Equal(good, File.ReadAllBytes(UAlbion.Game.State.SavedGameInfo.Mend(disk, assets, File_, _ => { })));
                before = Everything();
                Save(game, "Next"); // Refused, it would cost the good one
                Assert.Equal(before, Everything());
                Assert.Single(game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>().Distinct());
            }

            game.Raise(new UAlbion.Game.Events.DismissMessageEvent());
            game.Frames(2);
        }

        // The next saving
        put();
        Save(game, "Next");
        Assert.Equal("Next", NameOf(File_));
        Assert.Empty(Directory.GetFiles(_folder, "*.new*").Concat(Directory.GetFiles(_folder, "*.whole")));
        Assert.Empty(game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>());
    }

    /// <summary>
    /// A copy that nobody could delete, and later an older program saved there that knows nothing of copies. The saved game is the newer one, but the copy won.
    /// In the writing itself there are only seconds between them, then the copy goes on winning, also over a mix that can be read
    /// </summary>
    [GameDataTheory]
    [InlineData("whole", 2, "S")]
    [InlineData("whole", 60 * 24 * 30, "S")]
    [InlineData("whole", 0.5, "W")]
    [InlineData("whole", 0, "W")]
    [InlineData("whole", -5, "W")]
    [InlineData("broken", 60, "W")]
    [InlineData("none", 60, "W")]
    public void AnOldCopyDoesntWinOverANewerGame(string saved, double minutesOlder, string counts)
    {
        var games = Games();
        var game = Start();
        var (disk, assets) = (game.Exchange.Resolve<IFileSystem>(), game.Exchange.Resolve<UAlbion.Formats.IAssetManager>());
        void put()
        {
            foreach (var x in Directory.GetFiles(_folder)) File.Delete(x);
            Put(File_, games[0], saved);
            Put(File_ + ".whole", games[2], "whole");
            File.SetLastWriteTimeUtc(File_ + ".whole", DateTime.UtcNow.AddMinutes(-minutesOlder));
        }

        put();
        var told = new List<string>();
        Assert.Equal(File_, UAlbion.Game.State.SavedGameInfo.Mend(disk, assets, File_, told.Add));
        Assert.Single(told);
        Assert.Equal(counts == "S"
            ? new Dictionary<string, byte[]> { ["SAVE.001"] = games[0], ["SAVE.001.old"] = games[2] } // Nothing is thrown away
            : new Dictionary<string, byte[]> { ["SAVE.001"] = games[2] }, Everything());
        UAlbion.Game.State.SavedGameInfo.Mend(disk, assets, File_, told.Add);
        Assert.Single(told); // Once only

        put();
        Save(game, "Next");
        Assert.Equal("Next", NameOf(File_));
        Assert.Equal(counts == "S" ? ["SAVE.001", "SAVE.001.old"] : new[] { "SAVE.001" }, Everything().Keys.Where(x => !x.EndsWith(".words", StringComparison.Ordinal) && !x.EndsWith(".time", StringComparison.Ordinal) && !x.EndsWith(".png", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

        if (counts != "S")
            return;

        put(); // The copy can't be touched even now
        using (new FileStream(File_ + ".whole", FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(games[0], File.ReadAllBytes(UAlbion.Game.State.SavedGameInfo.Mend(disk, assets, File_, _ => { })));
            Save(game, "Next");
            Assert.Equal("Next", NameOf(File_));
        }

        Assert.Equal(File_, UAlbion.Game.State.SavedGameInfo.Mend(disk, assets, File_, _ => { }));
    }

    /// <summary>The same for the writing alone: if the new one can't be written, the newer of the two is still in its place</summary>
    [Fact]
    public void TheNewerOneStaysIfNothingCanBeWritten()
    {
        File.WriteAllBytes(File_, Old);
        File.WriteAllBytes(File_ + ".whole", New);
        File.SetLastWriteTimeUtc(File_ + ".whole", DateTime.UtcNow.AddHours(-1));
        using (new FileStream(File_ + ".new", FileMode.Create, FileAccess.Write, FileShare.None))
        using (new FileStream(File_ + ".new2", FileMode.Create, FileAccess.Write, FileShare.None))
            Assert.ThrowsAny<IOException>(() => _disk.WriteSafely(File_, New));
        Assert.Equal(Old, File.ReadAllBytes(File_));
        Assert.Equal(New, File.ReadAllBytes(File_ + ".old"));
    }

    [Fact]
    public void OldCopiesOfTheSettingsDontWin()
    {
        var disk = new RedirectedSettings(_disk);
        File.WriteAllText(Path.Combine(_folder, "settings.json"), """{ "ConfigVersion": 1, "User.Audio.MusicVolume": 33 }""");
        File.WriteAllText(Path.Combine(_folder, "settings.json.whole"), """{ "ConfigVersion": 1, "User.Audio.MusicVolume": 77 }""");
        foreach (var (hours, expected) in new[] { (0, 77), (-1, 33) })
        {
            File.SetLastWriteTimeUtc(Path.Combine(_folder, "settings.json.whole"), DateTime.UtcNow.AddHours(hours));
            var settings = new UAlbion.Game.Settings.SettingsManager();
            new UAlbion.Api.Eventing.EventExchange().Register<IFileSystem>(_disk).Register<IPathResolver>(disk).Register<IJsonUtil>(new UAlbion.Formats.FormatJsonUtil()).Attach(settings);
            settings.Reload();
            Assert.Equal(expected, V.User.Audio.MusicVolume.Read(settings));
        }
    }

    /// <summary>The power went while one game was written over another. 74 of 507 of such mixes can be read, but they are neither of the two</summary>
    [GameDataFact]
    public void AMixOfTwoGamesNeverCounts()
    {
        var game = Start("Map.Jirinaar 45 54"); // The other way round none of them can be read
        Save(game, "Old");
        var old = File.ReadAllBytes(File_);
        game.Game.Do("load_map Map.TorontoBegin");
        for (int i = 0; i < 5; i++) { game.Raise(new UAlbion.Game.Events.DismissMessageEvent()); game.Frame(); }
        game.Frames(200);
        Save(game, "New"); // As long as the other name, or nothing behind it is where it was
        var next = File.ReadAllBytes(File_);
        var (disk, assets) = (game.Exchange.Resolve<IFileSystem>(), game.Exchange.Resolve<UAlbion.Formats.IAssetManager>());
        int seen = 0, readable = 0;
        for (int k = 512; k < next.Length; k += 512)
        {
            var mix = next[..k].Concat(old.Skip(k)).ToArray();
            if (mix.AsSpan().SequenceEqual(old) || mix.AsSpan().SequenceEqual(next)) continue;
            File.WriteAllBytes(File_, mix);
            File.WriteAllBytes(File_ + ".whole", next);
            if (UAlbion.Game.State.SavedGameInfo.IsReadable(disk, assets, File_)) readable++;
            Assert.Equal(File_, UAlbion.Game.State.SavedGameInfo.Mend(disk, assets, File_, _ => { }));
            Assert.True(File.ReadAllBytes(File_).AsSpan().SequenceEqual(next), $"{k}");
            Assert.False(File.Exists(File_ + ".whole"));
            seen++;
        }

        Assert.True(seen > 200 && readable > 10, $"{seen} mixes, {readable} can be read"); // Otherwise this proves nothing
    }

    /// <summary>Settings that can't be read ended the program at each start</summary>
    [GameDataTheory]
    [InlineData(null)]
    [InlineData(".new")]
    [InlineData(".whole")]
    public void BrokenSettingsAreNoReasonNotToStart(string copy)
    {
        var disk = new RedirectedSettings(_disk);
        File.WriteAllText(Path.Combine(_folder, "settings.json"), """{ "ConfigVersion": 1, "User.Aud""");
        if (copy != null) File.WriteAllText(Path.Combine(_folder, "settings.json" + copy), """{ "ConfigVersion": 1, "User.Audio.MusicVolume": 77 }""");
        var exchange = new UAlbion.Api.Eventing.EventExchange();
        var settings = new UAlbion.Game.Settings.SettingsManager();
        exchange.Register<IFileSystem>(_disk).Register<IPathResolver>(disk).Register<IJsonUtil>(new UAlbion.Formats.FormatJsonUtil()).Attach(settings);
        settings.Reload();
        Assert.Equal(copy != null ? 77 : V.User.Audio.MusicVolume.DefaultValue, V.User.Audio.MusicVolume.Read(settings));
    }

    sealed class RedirectedSettings(FileSystem disk) : IPathResolver
    {
        public string BasePath => disk.CurrentDirectory;
        public string GetPath(string pathName) => BasePath;
        public string ResolvePath(string relative) => Path.Combine(BasePath, Path.GetFileName(relative));
        public string ResolvePathAbsolute(string relative) => ResolvePath(relative);
        public void RegisterPath(string name, string path) { }
    }

    /// <summary>Saved games and the settings are never emptied before the new ones are there</summary>
    [GameDataFact]
    public void SavedGamesAndSettingsAreWrittenThatWay()
    {
        var emptied = new List<string>();
        HeadlessGame.IsHidden = _ => false; // So the disk is the one that tells
        MouseGame game;
        try { game = new MouseGame("Map.TorontoBegin 31 76"); }
        finally { HeadlessGame.IsHidden = null; }
        game.Exchange.Resolve<IPathResolver>().RegisterPath("SAVES", _folder);
        for (int i = 0; i < 2; i++) game.Exchange.Raise(new UAlbion.Game.Events.SaveGameEvent(1, $"Game {i}"), null);
        var before = File.ReadAllBytes(File_);
        Assert.True(before.Length > 10_000);
        HidingFileSystem.IsEmptied = emptied.Add;
        game.Exchange.Raise(new UAlbion.Game.Events.SaveGameEvent(1, "Another one"), null);
        Assert.NotEqual(before, File.ReadAllBytes(File_));
        game.Exchange.Resolve<IFileSystem>().WriteAllBytes(Path.Combine(_folder, "control"), []);
        Assert.Contains(emptied, x => x.EndsWith("control", StringComparison.Ordinal)); // It does tell
        Assert.DoesNotContain(emptied, x => x.EndsWith("SAVE.001", StringComparison.Ordinal));

        HidingFileSystem.IsEmptied = x => Assert.Fail(x);
        var settings = new UAlbion.Formats.VarSet("Test");
        settings.SetValue("Of a player", "ěšč");
        UAlbion.Formats.Parsers.VarSetLoader.Save(settings, Path.Combine(_folder, "settings.json"), new HidingFileSystem(_disk, _ => false, null), new UAlbion.Formats.FormatJsonUtil());
        Assert.Contains("Of a player", File.ReadAllText(Path.Combine(_folder, "settings.json")), StringComparison.Ordinal);
    }
}
