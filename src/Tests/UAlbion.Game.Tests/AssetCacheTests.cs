using System;
using System.Runtime.CompilerServices;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Api.Visual;
using UAlbion.Game.Assets;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Game.Tests;

public class AssetCacheTests
{
    static readonly AssetId Used = new(AssetType.Item, 1);
    static readonly AssetId Picture = new(AssetType.Wall, 1);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Fill(AssetCache cache)
    {
        cache.Add(Used, null, new object(), null);
        cache.Add(Picture, null, new SimpleTexture<byte>(null, 1, 1), null);
    }

    static AssetCache Build(out EventExchange exchange)
    {
        exchange = new EventExchange();
        var cache = new AssetCache();
        exchange.Attach(cache);
        Fill(cache);
        return cache;
    }

    static void Collect()
    {
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
    }

    /// <summary>It was let go at once, as the limit lay half a minute in the future</summary>
    [Fact]
    public void WhatHasJustBeenUsedStays()
    {
        var cache = Build(out var exchange);
        exchange.Raise(new CycleCacheEvent(), null);
        Collect();
        exchange.Raise(new CycleCacheEvent(), null);
        Assert.NotNull(cache.Get(Used, null));
    }

    /// <summary>Nobody asks for it for minutes, but somebody holds it: then whoever asks at last gets this very object</summary>
    [Fact]
    public void WhatSomebodyHoldsStays()
    {
        var cache = Build(out var exchange);
        var held = new UAlbion.Formats.AssetLoadResult(new AssetId(AssetType.Wall, 2), new object(), null);
        cache.Add(held, null);
        try
        {
            AssetCache.Now = () => DateTime.UtcNow.AddMinutes(2);
            exchange.Raise(new CycleCacheEvent(), null);
            Collect();
            exchange.Raise(new CycleCacheEvent(), null);
            Assert.Same(held, cache.Get(held.AssetId, null));
            Assert.Null(cache.Get(Used, null));
        }
        finally { AssetCache.Now = () => DateTime.UtcNow; }
    }

    /// <summary>A game changes its things, but never a picture</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherGameKeepsThePictures(bool isGame)
    {
        var cache = Build(out var exchange);
        exchange.Raise(new ReloadAssetsEvent { KeepsPictures = isGame }, null);
        Assert.Null(cache.Get(Used, null));
        Assert.Equal(isGame, cache.Get(Picture, null) != null);
    }
}
