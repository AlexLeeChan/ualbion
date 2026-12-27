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
