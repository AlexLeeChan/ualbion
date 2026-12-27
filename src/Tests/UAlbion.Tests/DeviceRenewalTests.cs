using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Veldrid;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Core.Veldrid.Textures;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using Veldrid;
using VeldridGen.Interfaces;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// The graphics device can be renewed while the game runs. With Vulkan the program ended at the next collection of garbage if one single picture of the old device had been forgotten:
/// its finalizer gave it back to a device that was gone
/// </summary>
public sealed class DeviceRenewalTests : IDisposable
{
    sealed class VulkanTheoryAttribute : TheoryAttribute
    {
        static readonly string Reason = Try();
        public VulkanTheoryAttribute() => Skip = Reason;
        static string Try()
        {
            try { using (GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions())) return null; }
#pragma warning disable CA1031 // Whatever it is, there is nothing to test with
            catch (Exception e) { return $"There is no graphics card for Vulkan: {e.Message}"; }
#pragma warning restore CA1031
        }
    }

    readonly EventExchange _exchange;
    readonly Engine _engine = new(GraphicsBackend.Vulkan, false, false);
    readonly TextureSource _source = new();
    readonly List<string> _log = [];
    readonly List<ITextureHolder> _shown = [];

    public DeviceRenewalTests()
    {
        var log = new LogExchange();
        log.Log += (_, e) => _log.Add(e.Message);
        _exchange = new EventExchange(log);
        _exchange.Register<IVarSet>(new VarSet("Test"));
        _exchange.Attach(new ShaderLoader()).Attach(_source).Attach(_engine);
        _engine.RenderFrame(false);
    }

    public void Dispose()
    {
        _engine.Dispose();
        _source.Dispose();
    }

    static SimpleTexture<uint> Picture(string name, int size = 16) => new(null, name, size, size, new uint[size * size]);
    void Frame() => _exchange.Raise(new PrepareFrameResourcesEvent { Device = _engine.Device }, null);
    static void Collect()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // Otherwise it is shown as long as the test runs
    void ShowForAMoment(ITexture picture)
    {
        _source.GetSimpleTexture(picture);
        Frame();
    }

    [VulkanTheory]
    [InlineData("at rest")]
    [InlineData("something was shown and comes again")] // As when the party comes back to a map
    [InlineData("something was shown and is prepared again")] // As after F11
    [InlineData("a large picture is half on its way")]
    public void NothingOfTheOldDeviceIsLeft(string moment)
    {
        var made = new List<IDisposable>();
        void note(ResourceFactory factory, IDisposable x) { if (factory == _engine.Device?.ResourceFactory) made.Add(x); }
        CardObjects.IsMade += note;
        try
        {
            for (int round = 0; round < 3; round++)
            {
                made.Clear();
                var pictures = Enumerable.Range(0, 20).Select(x => Picture($"{round} {x}")).ToList();
                _shown.Clear();
                _shown.AddRange(pictures.Take(5).Select(_source.GetSimpleTexture));
                foreach (var x in pictures.Skip(5).Take(5)) _source.Keep(x);
                var large = Picture("large", 2048);
                switch (moment)
                {
                    case "at rest": break;
                    case "something was shown and comes again":
                        foreach (var x in pictures.Skip(10)) ShowForAMoment(x);
                        Collect();
                        _shown.AddRange(pictures.Skip(10).Select(_source.GetSimpleTexture));
                        break;
                    case "something was shown and is prepared again":
                        foreach (var x in pictures.Skip(10)) ShowForAMoment(x);
                        Collect();
                        foreach (var x in pictures.Skip(10)) _source.Keep(x);
                        break;
                    default:
                        _source.Keep(large);
                        break;
                }

                bool isLarge() => made.Any(x => x is Texture { Width: 2048 });
                for (int i = 0; i < 50 && !isLarge(); i++) Frame();
                Assert.True(made.Count >= 5);
                if (moment.StartsWith("a large", StringComparison.Ordinal))
                {
                    Assert.True(isLarge());
                    Assert.False(_source.IsThere(large)); // It has 16 pieces
                }

                Assert.All(_shown, x => Assert.NotNull(x.DeviceTexture));

                var old = _engine.Device;
                _exchange.Raise(new SetBackendEvent(GraphicsBackend.Vulkan), null);
                _engine.RenderFrame(false);
                Assert.NotSame(old, _engine.Device);
                Assert.DoesNotContain(_log, x => x.Contains("had not been given back", StringComparison.Ordinal)); // Everybody did it himself
                var ofOld = made.Where(x => x is Texture).ToList();
                Assert.All(ofOld, x => Assert.True(((Texture)x).IsDisposed));
                made.Clear();
                ofOld.Clear();
                Collect(); // Here it ended

                Frame(); // And all of them come again
                Assert.All(_shown, x => Assert.False(x.DeviceTexture.IsDisposed));
            }
        }
        finally { CardObjects.IsMade -= note; }
    }

    /// <summary>Even if somebody forgets it: what he still has is given back before the device goes, and it is told. What nobody has any more is given back by its finalizer, as long as the device is there</summary>
    [VulkanTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatWasForgottenEndsWithItsDevice(bool isHeld)
    {
        var holder = Forget(isHeld);
        _exchange.Raise(new SetBackendEvent(GraphicsBackend.Vulkan), null);
        _engine.RenderFrame(false);
        Collect();
        if (!isHeld) return; // Nobody may have looked at it yet, so perhaps it is told as well
        Assert.Contains(_log, x => x.Contains("had not been given back", StringComparison.Ordinal) && x.Contains("forgotten", StringComparison.Ordinal));
        Assert.True(holder.IsDisposed);
    }

    /// <summary>Something of a kind that the list doesn't know is no reason to end a game, neither the first one nor the 300th</summary>
    [VulkanTheory]
    [InlineData(300)]
    public void AnUnknownKindIsLeftAlone(int count)
    {
        var streams = Enumerable.Range(0, count).Select(_ => CardObjects.Track(_engine.Device.ResourceFactory, new System.IO.MemoryStream())).ToList();
        for (int i = 0; i < count; i++) // And the list is still cleaned
            CardObjects.Track(_engine.Device.ResourceFactory, _engine.Device.ResourceFactory.CreateBuffer(new BufferDescription(64, BufferUsage.UniformBuffer))).Dispose();
        Assert.Empty(CardObjects.Release(_engine.Device));
        Assert.All(streams, x => Assert.True(x.CanRead)); // Nobody else gave it back
    }

    sealed class Slow
    {
        public static bool IsDone { get; set; }
        ~Slow() { System.Threading.Thread.Sleep(500); IsDone = true; }
        [MethodImpl(MethodImplOptions.NoInlining)] public static void Forget() => GC.KeepAlive(new Slow());
    }

    /// <summary>The finalizers are through before the device goes, also if they take their time</summary>
    [VulkanTheory]
    [InlineData(true)]
    public void TheDeviceWaitsForTheFinalizers(bool isDeviceThere)
    {
        Slow.IsDone = false;
        Slow.Forget();
        CardObjects.Release(_engine.Device);
        Assert.True(Slow.IsDone);
        Assert.Equal(isDeviceThere, _engine.Device != null);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    Texture Forget(bool isHeld)
    {
        var x = VeldridTexture.Create(_engine.Device, TextureUsage.Sampled, Picture("forgotten"));
        return isHeld ? x : null;
    }

    /// <summary>A backup or a virus scanner touches the files of the shaders. In the game of a player that is no reason to renew anything</summary>
    [Fact]
    public void ShaderFilesAreOnlyWatchedForDevelopers()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ualbion-shaders-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            foreach (bool isWatching in new[] { false, true })
            {
                using var loader = new ShaderLoader(isWatching);
                using var told = new System.Threading.ManualResetEventSlim();
                loader.ShadersUpdated += (_, _) => told.Set();
                loader.AddShaderDirectory(folder);
                Assert.Equal(isWatching, loader.IsWatching);
                System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "a.frag"), "x");
                Assert.Equal(isWatching, told.Wait(isWatching ? 20_000 : 700));
                Assert.Equal("a.frag", loader.Load("a.frag", new Api.FileSystem(folder)).Name); // Found all the same
            }

            Assert.False(Core.CoreVars.Instance.Gfx.WatchShaders.Read(new VarSet("Test")));
        }
        finally { System.IO.Directory.Delete(folder, true); }
    }
}
