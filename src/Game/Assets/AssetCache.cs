using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Game.Events;
using static System.FormattableString;

namespace UAlbion.Game.Assets;

public class AssetCache : Component
{
    readonly Lock _syncRoot = new();

    // The special assets are single ones, some of them texts
    static readonly HashSet<AssetType> LocalisedTypes = [.. Enum.GetValues<AssetType>()
        .Where(x => x == AssetType.Special || typeof(AssetType).GetField(x.ToString())!.IsDefined(typeof(LocalisedAttribute), false))];

    class Entry
    {
        public WeakReference Weak;
        public AssetLoadResult Strong;
        public DateTime LastAccessed;
    }

    readonly Dictionary<string, Dictionary<AssetId, Entry>> _langCache = [];
    readonly Dictionary<AssetId, Entry> _cache = [];
    readonly Dictionary<AssetId, Entry> _others = []; // Of the other set, HD or not, without any language

    /// <summary>Tests say something else</summary>
    public static Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    public AssetCache()
    {
        On<CycleCacheEvent>(_ =>
        {
            lock (_syncRoot)
            {
                static void Cycle(Dictionary<AssetId, Entry> cache, DateTime threshold)
                {

                    foreach (var key in cache.Keys.ToList())
                    {
                        var entry = cache[key];
                        if (entry.Strong != null)
                        {
                            if (entry.LastAccessed > threshold)
                                continue;

                            entry.Strong = null;
                        }

                        if (entry.Strong == null && entry.Weak.Target == null)
                            cache.Remove(key);
                    }
                }

                var threshold = Now().AddSeconds(-30); // Whatever has been used since stays

                Cycle(_cache, threshold);
                Cycle(_others, threshold);

                List<string> emptyLanguages = null;
                foreach (var kvp in _langCache)
                {
                    Cycle(kvp.Value, threshold);
                    if (kvp.Value.Count == 0)
                    {
                        emptyLanguages ??= [];
                        emptyLanguages.Add(kvp.Key);
                    }
                }

                if (emptyLanguages != null)
                    foreach (var lang in emptyLanguages)
                        _langCache.Remove(lang);
            }
        });

        On<ReloadAssetsEvent>(e =>
        {
            lock (_syncRoot)
            {
                static bool isPicture(Entry x) => (x.Strong ?? x.Weak.Target as AssetLoadResult)?.Asset is ITexture or ITileGraphics;
                foreach (var cache in _langCache.Values.Append(_cache).Append(_others))
                    foreach (var id in cache.Where(x => !e.KeepsPictures || !isPicture(x.Value)).Select(x => x.Key).ToList())
                        cache.Remove(id);
            }
        });

        On<ReloadTextsEvent>(e =>
        {
            lock (_syncRoot)
            {
                foreach (var id in _cache.Keys.Where(x => LocalisedTypes.Contains(x.Type) || e.Others.Contains(x)).ToList())
                    _cache.Remove(id);
                foreach (var id in e.Others)
                    _others.Remove(id);
                _langCache.Clear();
            }
        });

        On<AssetUpdatedEvent>(e =>
        {
            lock (_syncRoot)
            {
                _cache.Remove(e.Id);
                _others.Remove(e.Id);
                foreach (var kvp in _langCache)
                    kvp.Value.Remove(e.Id);
            }
        });

        On<AssetStatsEvent>(_ =>
        {
            var sb = new StringBuilder();
            sb.AppendLine("Asset Statistics:");

            lock (_syncRoot)
            {
                static void Dump(StringBuilder sb2, Dictionary<AssetId, Entry> cache, string lang)
                {
                    var countByType = cache.Keys
                        .GroupBy(x => x.Type)
                        .Select(x => (x.Key, x.Count()))
                        .OrderBy(x => x.Key.ToString());

                    if (lang == null)
                    {
                        foreach (var (type, count) in countByType)
                            sb2.AppendLine(Invariant($"    {type}: {count} items"));
                    }
                    else
                    {
                        foreach (var (type, count) in countByType)
                            sb2.AppendLine(Invariant($"    {type} ({lang}): {count} items"));
                    }
                }

                Dump(sb, _cache, "");
                foreach (var kvp in _langCache)
                    Dump(sb, kvp.Value, kvp.Key);
            }
            Info(sb.ToString());
        });
    }

    public bool HasAny { get { lock (_syncRoot) return _cache.Count + _langCache.Count > 0; } }

    /// <summary>The HD pictures are switched on or off</summary>
    public void Exchange(Func<AssetId, bool> hasTwo)
    {
        lock (_syncRoot)
        {
            foreach (var cache in _langCache.Values)
                foreach (var id in cache.Keys.Where(hasTwo).ToList())
                    cache.Remove(id);

            var shown = _cache.Where(x => hasTwo(x.Key)).ToList();
            var others = _others.ToList();
            _others.Clear();
            foreach (var (id, entry) in shown)
            {
                _cache.Remove(id);
                _others[id] = entry;
            }

            foreach (var (id, entry) in others)
                _cache[id] = entry;
        }
    }

    public AssetLoadResult GetOther(AssetId id)
    {
        lock (_syncRoot)
            return _others.TryGetValue(id, out var entry) ? entry.Strong ?? (AssetLoadResult)entry.Weak.Target : null;
    }

    public void AddOther(AssetLoadResult result)
    {
        lock (_syncRoot)
            _others[result.AssetId] = new Entry { LastAccessed = Now(), Strong = result, Weak = new WeakReference(result) };
    }

    public void ClearOthers()
    {
        lock (_syncRoot)
            _others.Clear();
    }

    public void Remove(AssetId id, bool isOther)
    {
        lock (_syncRoot)
            (isOther ? _others : _cache).Remove(id);
    }

    Dictionary<AssetId, Entry> GetCache(string language)
    {
        var cache = _cache;
        if (language != null)
            _langCache.TryGetValue(language, out cache);

        return cache;
    }

    Dictionary<AssetId, Entry> GetOrAddCache(string language)
    {
        var cache = _cache;
        if (language != null)
        {
            if (!_langCache.TryGetValue(language, out cache))
            {
                cache = [];
                _langCache[language] = cache;
            }
        }

        return cache;
    }

    public AssetLoadResult Get(AssetId key, string language)
    {
        lock (_syncRoot)
        {
            var cache = GetCache(language);
            if (cache == null || !cache.TryGetValue(key, out var entry))
                return null;

            entry.LastAccessed = Now();
            return entry.Strong ?? (AssetLoadResult)entry.Weak.Target;
        }
    }

    public void Add(AssetId id, string language, object asset, AssetNode node) => Add(new AssetLoadResult(id, asset, node), language);

    /// <summary>Whoever holds this object keeps it in here as well, however long nobody asks for it</summary>
    public void Add(AssetLoadResult result, string language)
    {
        ArgumentNullException.ThrowIfNull(result);
        lock (_syncRoot)
            GetOrAddCache(language)[result.AssetId] = new Entry { LastAccessed = Now(), Strong = result, Weak = new WeakReference(result) };
    }
}