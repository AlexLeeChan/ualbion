using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Config.Properties;
using UAlbion.Formats;
using UAlbion.Game.Assets;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Pictures are read by other threads while the game goes on. Whatever both of them use has to stand it: a table that is changed by two at once is broken from then on, and each question ends the game</summary>
public class ThreadsTests
{
    const int Rounds = 60;
    static void Together(int count, Action<int> work) // All of them begin at the same moment
    {
        using var start = new Barrier(count);
        var threads = Enumerable.Range(0, count).Select(i => Task.Factory.StartNew(() => { start.SignalAndWait(); work(i); }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        Task.WaitAll(threads);
    }

    [Fact]
    public void Names()
    {
        for (int round = 0; round < Rounds; round++)
        {
            var mapping = new AssetMapping().RegisterAssetType(typeof(Base.Item), AssetType.Item);
            Together(6, _ =>
            {
                for (int i = 1; i < 460; i++)
                    Assert.Equal($"Item.{(Base.Item)i}", mapping.IdToName(new AssetId(AssetType.Item, i)));
            });
        }
    }

    [Fact]
    public void Settings()
    {
        for (int round = 0; round < Rounds; round++)
        {
            var settings = new VarSet("Test");
            for (int i = 0; i < 20; i++) settings.SetValue($"There{i}", i);
            Together(4, thread =>
            {
                for (int i = 0; i < 400; i++)
                {
                    if (thread == 0)
                    {
                        settings.SetValue($"New{i}", i);
                        if (i > 200) settings.ClearValue($"New{i - 100}");
                        continue;
                    }

                    Assert.True(settings.TryGetValue($"There{i % 20}", out var value));
                    Assert.Equal(i % 20, value);
                    Assert.True(settings.Keys.Count() >= 20);
                }
            });
        }
    }

    /// <summary>The game begins a picture while other threads count what they do</summary>
    [Fact]
    public void Times()
    {
        for (int round = 0; round < Rounds; round++)
            Together(4, thread =>
            {
                for (int i = 0; i < 300; i++)
                {
                    if (thread == 0) PerfTracker.BeginFrame();
                    else if (thread == 1) PerfTracker.IncrementFrameCounter($"Test counter {round} {i}");
                    else using (PerfTracker.FrameEvent($"Test {thread} {round} {i}")) { }
                }
            });
        PerfTracker.Clear();
    }

    [Fact]
    public void Fingerprints()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"ualbion-threads-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            const int files = 200;
            for (int i = 0; i < files; i++) File.WriteAllText(Path.Combine(folder, $"{i}.txt"), $"File {i}", Encoding.ASCII);
            var disk = new FileSystem(folder);
            var mod = new ModContext("Test", new JsonUtil(), disk, AssetMapping.Global);
            var contexts = Enumerable.Range(0, files).Select(i =>
            {
                var node = new AssetNode(new AssetId(AssetType.Item, i + 1));
                node.SetProperty(AssetProps.Filename, $"{i}.txt");
                node.SetProperty(AssetProps.Sha256Hash, "Another");
                return new AssetLoadContext(new AssetId(AssetType.Item, i + 1), node, mod);
            }).ToList();
            for (int round = 0; round < 60; round++)
            {
                var locator = new AssetLocator();
                new EventExchange().Register<IPathResolver>(new PathResolver(folder, "ualbion-threads")).Attach(new AssetLoaderRegistry()).Attach(new ContainerRegistry()).Attach(locator);
                Together(6, _ =>
                {
                    foreach (var context in contexts)
                    {
                        var searched = new List<string>();
                        Assert.Null(locator.LoadAsset(context, null, searched)); // Not the file that is wanted
                        Assert.Contains("actual hash", Assert.Single(searched), StringComparison.Ordinal);
                    }
                });
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
