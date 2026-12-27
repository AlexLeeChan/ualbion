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

        Assert.Contains(SafeFile.CopiesOf(File_).Prepend(File_), IsWhole);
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
        Assert.Equal(Old, File.ReadAllBytes(File_ + ".new"));
        _disk.Exchange("SAVE.001.new", "SAVE.001"); // As SavedGameInfo.Mend does it
        Assert.Equal(Old, File.ReadAllBytes(File_));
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

    MouseGame Start()
    {
        File.Delete(File_);
        var game = new MouseGame("Map.TorontoBegin 31 76");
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
    [InlineData(98, false)]
    public void ThePlayerHearsThatSomebodyUsesTheFile(ushort place, bool isWindow)
    {
        var game = Start();
        var file = Path.Combine(_folder, $"SAVE.{place:D3}");
        Save(game, "Before", place);
        var lines = new List<string>();
        game.Exchange.Attach(new UAlbion.Api.Eventing.AdHocComponent("lines", x => x.On<UAlbion.Game.Events.DescriptionTextEvent>(e => lines.Add(string.Concat(e.Source.GetBlocks().Select(y => y.Text))))));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) Save(game, "After", place);
        Assert.Equal("After", NameOf(file));
        Assert.Equal(isWindow ? 1 : 0, game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>().Distinct().Count());
        Assert.Equal(isWindow ? 0 : 1, lines.Count(x => x.Contains("Another program", StringComparison.Ordinal)));
    }

    /// <summary>Whoever ends the program from the menu is told if the last moment couldn't be saved, and is still there. If he wants to go all the same, he can</summary>
    [GameDataFact]
    public void NobodyLeavesWithoutKnowing()
    {
        var game = Start();
        bool hasQuit = false;
        game.Exchange.Attach(new UAlbion.Game.Gui.Menus.MainMenuLogic()).Attach(new UAlbion.Api.Eventing.AdHocComponent("quit", x => x.On<UAlbion.Core.Events.QuitEvent>(_ => hasQuit = true)));
        var logic = game.Exchange.Resolve<UAlbion.Game.Gui.Menus.IMainMenuLogic>();
        var file = Path.Combine(_folder, "SAVE.098");
        Save(game, "Before", 98);
        game.Frames(200); // The game has gone on
        void quit()
        {
            _ = logic.Quit();
            game.Frames(2);
            game.Raise(new UAlbion.Game.Events.RespondEvent(1));
            game.Frames(3);
        }

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            quit();
            Assert.False(hasQuit);
            Assert.Single(game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>().Distinct());
            game.Raise(new UAlbion.Game.Events.DismissMessageEvent());
            game.Frames(3);
            Assert.False(hasQuit);
            quit();
            Assert.True(hasQuit);
        }

        Assert.Equal("Before", NameOf(file));
    }

    /// <summary>Settings that can't be read ended the program at each start</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void BrokenSettingsAreNoReasonNotToStart(bool isCopyThere)
    {
        var disk = new RedirectedSettings(_disk);
        File.WriteAllText(Path.Combine(_folder, "settings.json"), """{ "ConfigVersion": 1, "User.Aud""");
        if (isCopyThere) File.WriteAllText(Path.Combine(_folder, "settings.json.new"), """{ "ConfigVersion": 1, "User.Audio.MusicVolume": 77 }""");
        var exchange = new UAlbion.Api.Eventing.EventExchange();
        var settings = new UAlbion.Game.Settings.SettingsManager();
        exchange.Register<IFileSystem>(_disk).Register<IPathResolver>(disk).Register<IJsonUtil>(new UAlbion.Formats.FormatJsonUtil()).Attach(settings);
        settings.Reload();
        Assert.Equal(isCopyThere ? 77 : V.User.Audio.MusicVolume.DefaultValue, V.User.Audio.MusicVolume.Read(settings));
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
