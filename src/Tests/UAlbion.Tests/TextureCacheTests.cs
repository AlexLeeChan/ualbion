using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Veldrid;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Core.Veldrid.Skybox;
using UAlbion.Core.Veldrid.Textures;
using Veldrid;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// Pictures that change while they are shown, e.g. the map of a dungeon. Whoever shows one asks for its place on the graphics card only once. Most of
/// these tests have no card and only note what would be sent there.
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

    /// <summary>With a real card, but without a window</summary>
    sealed class CardFactAttribute : FactAttribute
    {
        static readonly string Reason = Try();
        public CardFactAttribute() => Skip = Reason;
        static string Try()
        {
            try { using (Card()) return null; }
#pragma warning disable CA1031 // Whatever it is, there is nothing to test with
            catch (Exception e) { return $"There is no graphics card for Direct3D 11: {e.Message}"; }
#pragma warning restore CA1031
        }
    }

    static GraphicsDevice Card() => GraphicsDevice.CreateD3D11(new GraphicsDeviceOptions());

    /// <summary>The map of a dungeon stood still because of this: its first picture was on the card, and no other one came</summary>
    [CardFact]
    public void APictureOnTheCardIsReplaced()
    {
        var cache = new TextureCache<Holder>(x => new Holder(x.Name), (device, x) =>
        {
            _sent.Add((x, ((IReadOnlyTexture<byte>)x).PixelData[0]));
            return VeldridTexture.Create(device, TextureUsage.Sampled, (IReadOnlyTexture<byte>)x);
        }, Picture("default"));
        _exchange.Attach(cache);
        var (shown, other) = (Picture("shown"), Picture("other"));
        var (holder, otherHolder) = (cache.GetTextureHolder(shown), cache.GetTextureHolder(other));
        using var card = Card();
        void frame(GraphicsDevice device) => _exchange.Raise(new PrepareFrameResourcesEvent { Device = device }, null);
        frame(card);
        var (first, untouched) = (holder.DeviceTexture, otherHolder.DeviceTexture);
        Assert.NotNull(first);
        Assert.NotNull(untouched);

        int told = 0;
        holder.PropertyChanged += (_, _) => told++;
        for (byte i = 1; i < 4; i++)
        {
            var before = holder.DeviceTexture;
            _sent.Clear();
            shown.MutablePixelData[0] = i;
            frame(card);
            frame(card); // Only once
            Assert.Equal([(shown, i)], _sent);
            Assert.NotSame(before, holder.DeviceTexture); // Whoever shows it hears of the new one, and the old one is given back
            Assert.False(holder.DeviceTexture.IsDisposed);
            Assert.True(before.IsDisposed);
            Assert.Equal(i, told);
        }

        // A new picture looks at all the others, but doesn't send them again
        _sent.Clear();
        var newHolder = cache.GetTextureHolder(Picture("new"));
        frame(card);
        Assert.Equal("new", Assert.Single(_sent).Texture.Name);
        Assert.Same(untouched, otherHolder.DeviceTexture);
        Assert.False(untouched.IsDisposed);

        // The card is lost and comes back, everything has to be sent again
        _exchange.Raise(new DestroyDeviceObjectsEvent(), null);
        Assert.Null(holder.DeviceTexture);
        Assert.True(untouched.IsDisposed);
        using var another = Card();
        _sent.Clear();
        _exchange.Raise(new DeviceCreatedEvent(another), null);
        frame(another);
        Assert.Equal(4, _sent.Count);
        Assert.False(holder.DeviceTexture.IsDisposed);
        Assert.False(otherHolder.DeviceTexture.IsDisposed);
        GC.KeepAlive(newHolder);
    }

    /// <summary>
    /// The parchment of the map was missing after the second change of the graphics device: it was sent, but whoever shows it still had the first one,
    /// which had been given back long ago
    /// </summary>
    [CardFact]
    public void WhoeverShowsAPictureHearsOfItAfterEveryChangeOfTheDevice()
    {
        var cache = new TextureCache<Texture2DHolder>(x => new Texture2DHolder(x.Name),
            static (device, x) => VeldridTexture.Create(device, TextureUsage.Sampled, (IReadOnlyTexture<byte>)x), Picture("default"));
        var shown = Picture("shown");
        var uniform = new SingleBuffer<SkyboxUniformInfo>(new SkyboxUniformInfo(), BufferUsage.UniformBuffer);
        var sampler = new SamplerHolder();
        _exchange.Attach(new ResourceLayoutSource()).Attach(cache).Attach(uniform).Attach(sampler);
        var set = new SkyboxResourceSet { Name = "set", Texture = cache.GetTextureHolder(shown), Sampler = sampler, Uniform = uniform };
        _exchange.Attach(set);

        for (int i = 0; i < 4; i++)
        {
            using var card = Card();
            using var commands = card.ResourceFactory.CreateCommandList();
            void frame()
            {
                commands.Begin();
                _exchange.Raise(new PrepareFrameResourcesEvent { Device = card, CommandList = commands }, null);
                _exchange.Raise(new PrepareFrameResourceSetsEvent { Device = card, CommandList = commands }, null);
                commands.End();
            }

            _exchange.Raise(new DeviceCreatedEvent(card), null);
            frame();
            var before = set.ResourceSet;
            Assert.NotNull(before);
            frame();
            Assert.Same(before, set.ResourceSet);

            shown.MutablePixelData[0]++;
            frame();
            Assert.True(before.IsDisposed, $"after {i} changes of the device");
            Assert.False(set.ResourceSet.IsDisposed);
            _exchange.Raise(new DestroyDeviceObjectsEvent(), null);
        }
    }

    /// <summary>It has changed, and before the next frame nobody shows it any more and its place is cleaned up. Then there is nothing to send</summary>
    [Fact]
    public void AChangedPictureCanBeForgotten()
    {
        var cache = Build();
        var picture = Picture("forgotten");
        Ask(cache, picture);
        Frame();
        picture.MutablePixelData[0] = 1;
        Ask(cache, picture);
        _sent.Clear();
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        cache.Cleanup();
        Frame();
        Assert.Empty(_sent);
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Otherwise the holder lives as long as the test
    static void Ask(TextureCache<Holder> cache, ITexture picture) => cache.GetTextureHolder(picture);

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
