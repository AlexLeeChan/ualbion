using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Core.Veldrid.Textures;
using Veldrid;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// Pictures that change while they are shown, e.g. the map of a dungeon. Whoever shows one asks for its place on the graphics card only once. Without a
/// card: the test only notes what would be sent there.
/// </summary>
public class TextureCacheTests(ITestOutputHelper output)
{
    sealed class Holder(string name) : TextureHolder(name) { protected override void Validate(Texture texture) { } }

    readonly EventExchange _exchange = new();
    readonly List<(ITexture Texture, byte First)> _sent = [];

    TextureCache<Holder> Build()
    {
        var cache = new TextureCache<Holder>(x => new Holder(x.Name), (_, x) =>
        {
            _sent.Add((x, ((IReadOnlyTexture<byte>)x).PixelData[0]));
            return null;
        }, Picture("default"));
        _exchange.Attach(cache);
        Frame();
        _sent.Clear();
        return cache;
    }

    static SimpleTexture<byte> Picture(string name) => new(null, name, 2, 2, new byte[4]);
    void Frame() => _exchange.Raise(new PrepareFrameResourcesEvent(), null);

    [Fact]
    public void APictureThatChangesIsSentWithTheNextFrame()
    {
        var cache = Build();
        var (shown, other) = (Picture("shown"), Picture("other"));
        var holders = new[] { cache.GetTextureHolder(shown), cache.GetTextureHolder(other) };
        Frame();
        Assert.Equal(2, _sent.Count(x => x.Texture == shown || x.Texture == other));

        for (byte i = 1; i < 4; i++) // Every time, not only once
        {
            _sent.Clear();
            Frame();
            Assert.Empty(_sent); // Nothing has changed
            shown.MutablePixelData[0] = i;
            Frame();
            Assert.Equal([(shown, i)], _sent);
        }

        GC.KeepAlive(holders);
    }

    /// <summary>Every picture is asked in every frame, so it must not cost anything</summary>
    [Fact]
    public void AskingAllPicturesIsCheap()
    {
        var cache = Build();
        var pictures = Enumerable.Range(0, 1000).Select(x => Picture($"{x}")).ToList();
        var holders = pictures.Select(cache.GetTextureHolder).ToList();
        for (int i = 0; i < 200; i++)
            Frame();

        _sent.Clear();
        long memory = GC.GetAllocatedBytesForCurrentThread();
        var time = Stopwatch.StartNew();
        for (int i = 0; i < 1000; i++)
            Frame();

        double microseconds = time.Elapsed.TotalMicroseconds / 1000;
        output.WriteLine($"{microseconds:F1} microseconds and {(GC.GetAllocatedBytesForCurrentThread() - memory) / 1000} bytes for each frame with {pictures.Count} pictures");
        Assert.Empty(_sent);
        Assert.True(microseconds < 1000);
        GC.KeepAlive(holders);
    }
}
