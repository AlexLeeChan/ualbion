using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Veldrid.Events;
using Veldrid;
using static System.FormattableString;

namespace UAlbion.Core.Veldrid.Textures;

/// <summary>
/// The pictures on the graphics card. Whoever shows one asks for its holder once and keeps it, so nobody else would notice that a picture has changed while
/// it is shown (the map of a dungeon, a film). Therefore all of them are asked for their version before every frame.
/// </summary>
sealed class TextureCache<T> : Component, IDisposable where T : TextureHolder
{
    record struct CacheEntry(WeakReference<T> Holder, Texture Texture, int Version);
    readonly Lock _syncRoot = new();
    readonly Dictionary<ITexture, CacheEntry> _cache = [];
    readonly Func<ITexture, T> _holderFactory;
    readonly Func<GraphicsDevice, ITexture, Texture> _textureFactory;
    readonly HashSet<ITexture> _dirtySet = [];
    readonly Dictionary<ITexture, T> _kept = []; // Without a holder as long as they are on their way
    readonly List<PictureInPieces> _onTheirWay = [];
    readonly T _defaultHolder;
    bool _allDirty = true;
    long _uploads;

    enum CacheAction { ForceCleanup, Cleanup, Update }

    public TextureCache(Func<ITexture, T> factory, Func<GraphicsDevice, ITexture, Texture> textureFactory, ITexture defaultTexture)
    {
        ArgumentNullException.ThrowIfNull(defaultTexture);
        _holderFactory = factory ?? throw new ArgumentNullException(nameof(factory));
        _textureFactory = textureFactory ?? throw new ArgumentNullException(nameof(textureFactory));

        // Make fallback texture
        _defaultHolder = factory(defaultTexture);
        _cache[defaultTexture] = new CacheEntry(new WeakReference<T>(_defaultHolder), null, 0);
        _dirtySet.Add(defaultTexture);

        On<PrepareFrameResourcesEvent>(e => Refresh(e.Device));
        On<DeviceCreatedEvent>(_ =>
        {
            lock (_syncRoot)
                Dirty();
        });
        On<DestroyDeviceObjectsEvent>(_ => Dispose());
    }

    protected override void Subscribed()
    {
        lock (_syncRoot)
            Dirty();
    }

    protected override void Unsubscribed() => Dispose();

    public T GetTextureHolder(ITexture texture) // Should never be called during rendering (i.e. between PrepareFrameResourcesEvent and swapping the video buffers)
    {
        if (texture == null)
            return _defaultHolder;

        lock (_syncRoot)
        {
            if (_cache.TryGetValue(texture, out var entry)
                && entry.Holder.TryGetTarget(out var holder))
            {
                if (entry.Version != texture.Version)
                {
                    holder.DeviceTexture = null;
                    Put(texture, new(entry.Holder, null, texture.Version));
                    Dirty(texture);
                }

                return holder;
            }

            holder = _holderFactory(texture);
            Put(texture, new(new WeakReference<T>(holder), null, texture.Version));
            Dirty(texture);
            if (_kept.ContainsKey(texture)) // It is shown before all of it has been sent
            {
                Turn(texture);
                _kept[texture] = holder;
            }

            return holder;
        }
    }

    /// <summary>There may be one that nobody has shown for a while, and that hasn't been cleaned up yet. It is given back here, nobody would do it later</summary>
    void Put(ITexture texture, CacheEntry entry)
    {
        if (_cache.TryGetValue(texture, out var old) && old.Texture != entry.Texture)
            old.Texture?.Dispose();
        _cache[texture] = entry;
    }

    /// <summary>See <see cref="ICardPictures"/></summary>
    public void Keep(ITexture texture)
    {
        lock (_syncRoot)
        {
            if (_kept.ContainsKey(texture))
                return;

            if (_cache.TryGetValue(texture, out var entry) && entry.Holder.TryGetTarget(out var holder))
            {
                _kept[texture] = holder;
                return;
            }

            _kept[texture] = null;
            _onTheirWay.Add(new PictureInPieces(texture));
        }
    }

    public void Forget(ITexture texture)
    {
        lock (_syncRoot)
        {
            _kept.Remove(texture);
            Turn(texture);
        }
    }

    public bool IsThere(ITexture texture)
    {
        lock (_syncRoot)
            return !_kept.TryGetValue(texture, out var holder) || holder != null;
    }

    void Turn(ITexture texture)
    {
        int i = _onTheirWay.FindIndex(x => x.Texture == texture);
        if (i < 0)
            return;

        _onTheirWay[i].Dispose();
        _onTheirWay.RemoveAt(i);
    }

    /// <summary>One piece of the first of them</summary>
    /// <returns>False if there is none</returns>
    public bool SendPiece(GraphicsDevice device)
    {
        lock (_syncRoot)
        {
            if (_onTheirWay.Count == 0)
                return false;

            var first = _onTheirWay[0];
            if (!first.Send(device))
                return true;

            var holder = _holderFactory(first.Texture);
            holder.DeviceTexture = first.Result;
            Put(first.Texture, new(new WeakReference<T>(holder), first.Result, first.Version));
            _kept[first.Texture] = holder;
            _onTheirWay.RemoveAt(0);
            _uploads++;
            return true;
        }
    }

    public void DumpStats(StringBuilder sb)
    {
        lock (_syncRoot)
        {
            long totalSize = 0;
            foreach (var entry in _cache.OrderBy(x => x.Key.SizeInBytes))
            {
                entry.Value.Holder.TryGetTarget(out var holder);
                var status = holder == null
                    ? "(unused)"
                    : "(active)";
                sb.AppendLine(Invariant($"    {status} {entry.Key.Name}: {entry.Key.SizeInBytes:N0} bytes"));
                totalSize += entry.Key.SizeInBytes;
                // TODO: Actual estimation of VRAM usage
            }
            sb.AppendLine(Invariant($"    Total Simple: {_cache.Count:N0} entries, {totalSize:N0} bytes, sent {_uploads:N0} times"));
        }
    }

    void Dirty(ITexture texture = null)
    {
        if (texture == null)
        {
            _allDirty = true;
            _dirtySet.Clear();
        }
        else
        {
            if (_allDirty)
                return;

            _dirtySet.Add(texture);
        }
    }

    void Refresh(GraphicsDevice device)
    {
        lock (_syncRoot)
        {
            if (!_allDirty)
                foreach (var (texture, entry) in _cache)
                    if (texture.Version != entry.Version)
                        _dirtySet.Add(texture);

            if (_allDirty || _dirtySet.Count > 0)
                Update(CacheAction.Update, device);
        }
    }

    public void Cleanup() => Update(CacheAction.Cleanup, null);
    public void Dispose() => Update(CacheAction.ForceCleanup, null);

    void Update(CacheAction action, GraphicsDevice device)
    {
        lock (_syncRoot)
        {
            IEnumerable<ITexture> keys = action == CacheAction.Update && _allDirty == false
                ? _dirtySet
                : _cache.Keys.ToList();

            foreach (var key in keys)
            {
                if (!_cache.TryGetValue(key, out var entry)) // Cleaned up since it has changed
                    continue;

                var (holderRef, texture, version) = entry;
                if (holderRef.TryGetTarget(out var holder)) // Is texture still referenced somewhere?
                {
                    if (action == CacheAction.Update)
                    {
                        if (texture == null || key.Version != version) // Not built yet, or out of date
                        {
                            version = key.Version;
                            texture?.Dispose();
                            using (LoadTimes.Of("sending to the card"))
                                texture = _textureFactory(device, key); // TODO: More efficient updates, partial updates etc
                            holder.DeviceTexture = texture;
                            _cache[key] = new(holderRef, texture, version);
                            _uploads++;
                        }
                    }
                    else if (texture != null && action == CacheAction.ForceCleanup) // Gfx subsystem shutting down? Dispose all
                    {
                        texture.Dispose();
                        holder.DeviceTexture = null;
                        _cache[key] = new(holderRef, null, version);
                    }
                }
                else // No longer used, always clean up the texture and remove cache entry
                {
                    texture?.Dispose();
                    _cache.Remove(key);
                }
            }

            if (action == CacheAction.ForceCleanup)
                foreach (var x in _onTheirWay)
                    x.Dispose();

            if (action == CacheAction.Update)
            {
                _allDirty = false;
                _dirtySet.Clear();
            }
        }
    }
}