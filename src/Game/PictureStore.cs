using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Textures;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game;

/// <summary>The walls and floors of a map that have been put together, of one of the two sets</summary>
public readonly record struct TilemapKey(MapId Map, bool IsHd, bool IsSmooth);

public interface IPictureStore
{
    bool HasTilemap(TilemapKey key);

    /// <summary>Null if it has to be put together</summary>
    IExtrudedTilemap FindTilemap(TilemapKey key);
    /// <param name="prepare">Not shown yet, and to be put together beside the game</param>
    void AddTilemap(TilemapKey key, IExtrudedTilemap tilemap, bool prepare);
}

/// <summary>
/// Keeps the HD pictures and those of the original, so that the switch only has to exchange them. Whatever is in use on this map is there in both sets a moment after the map:
/// read by other threads, sent to the graphics card in small pieces. Those of former maps stay as long as there is room, the oldest go first (V.User.Gameplay.HdMemory)
/// </summary>
public sealed class PictureStore : GameServiceComponent<IPictureStore>, IPictureStore, IDisposable
{
    const float SecondsUntilQuiet = 1; // After a map has come
    const float SecondsBetweenLooks = 0.25f; // Has something else come onto the screen?

    sealed class Kept
    {
        public AssetLoadResult Picture;
        public IExtrudedTilemap Tilemap;
        public Task Work; // Until it is put together. Its threads only have these pictures, and nobody else has them until then
        public CancellationTokenSource Cancel; // Of that work
        public long Bytes;
        public bool IsOnCard;
        public bool HasStandIns; // Walls: perhaps an HD picture of them couldn't be read
        public int Visit; // The number of the map on which it was used last
        public IEnumerable<ITexture> Textures => Tilemap != null ? PartsOf(Tilemap) : [TextureOf(Picture)];
    }

    static readonly bool[] Both = [false, true];
    readonly Dictionary<(AssetId Id, bool IsHd), Kept> _pictures = [];
    readonly Dictionary<TilemapKey, Kept> _tilemaps = [];
    readonly HashSet<(AssetId Id, bool IsHd)> _missing = []; // Can't be read
    readonly HashSet<TilemapKey> _missingTilemaps = []; // Can't be put together beside the game
    readonly Dictionary<AssetId, bool> _hasTwo = [];
    List<AssetId> _always;
    List<(AssetId Id, bool IsHd)> _asked;
    Task<IReadOnlyDictionary<AssetId, AssetLoadResult>[]> _reading;
    CancellationTokenSource _cancel = new();
    int _visit;
    float _sinceMap;
    float _sinceLook;
    long _mostPerVisit; // Room for the next map
    bool _hasNoRoom; // Not even for this map alone
    bool _hasCollected; // Once for each map, one could notice it
    bool _isPreparing; // Something of the other set has been asked for since the last end of it

    public PictureStore()
    {
        On<EngineUpdateEvent>(e =>
        {
            _sinceMap += e.DeltaSeconds;
            _sinceLook += e.DeltaSeconds;
            if (KeepsBoth)
            {
                if (_sinceMap >= SecondsUntilQuiet && _sinceLook >= SecondsBetweenLooks)
                    Look();
            }
            else if (_isPreparing && !IsHurried) // Whoever waited has it, or doesn't want it any more. Nobody else looks for what has been read
            {
                StopReading();
                ForgetOthers();
            }
        });
        On<UnloadMapEvent>(_ => TryAgain());
        After<LoadMapEvent>(_ =>
        {
            (_sinceMap, _hasNoRoom, _hasCollected, IsReady) = (0, false, false, false);
            _visit++;
            MakeRoom(_mostPerVisit); // Nobody notices the moment here
            _hasCollected = false;
        });
        On<ReloadAssetsEvent>(_ => Clear());
    }

    /// <summary>What Windows says that the program has. Tests say something else, all of them are one program</summary>
    public static Func<long> MemoryOfProgram { get; set; } = () => Environment.WorkingSet;

    long Limit => (long)Math.Max(0, ReadVar(V.User.Gameplay.HdMemory)) << 20;
    long LimitOnCard => TryResolve<ICardPictures>() is { Capacity: > 0 } card ? Math.Min(Limit, card.Capacity / 2) : Limit;
    public long BytesOnCard => _pictures.Values.Concat(_tilemaps.Values).Where(x => x.IsOnCard).Sum(x => x.Bytes);
    public string State { get; private set; } = ""; // For the harness: what is still to come
    public int MapCount => _pictures.Values.Concat(_tilemaps.Values).Select(x => x.Visit).Distinct().Count();

    /// <summary>Everything that is in use is there in both sets</summary>
    public bool IsReady { get; private set; }

    /// <summary>Somebody waits for the other set, also if nothing is kept otherwise</summary>
    public bool IsHurried { get; set; }

    static ITexture TextureOf(AssetLoadResult picture) => picture.Asset as ITexture ?? (picture.Asset as ITileGraphics)?.Texture;
    static IEnumerable<CompositedTexture> PartsOf(IExtrudedTilemap x) => new[] { x.DayWalls, x.DayFloors, x.NightWalls, x.NightFloors }.Where(y => y != null);
    static bool IsPartOfAnother(AssetId id) => id.Type is AssetType.Wall or AssetType.WallOverlay or AssetType.Floor; // The card only gets what is put together from them

    bool HasTwo(IModApplier mods, AssetId id)
    {
        if (!_hasTwo.TryGetValue(id, out var result))
            _hasTwo[id] = result = mods.IsInHd(id);
        return result;
    }

    /// <summary>What is in use, and is it all there? If not, the next step towards it is taken</summary>
    public void Look()
    {
        _sinceLook = 0;
        if (TryResolve<IModApplier>() is not { HasHd: true } mods || TryResolve<IVideoManager>()?.IsFilmRunning == true)
            return;

        IsReady = false;
        if (_reading != null)
        {
            if (!_reading.IsCompleted)
                return;
            TakeWhatWasRead(mods);
        }

        var ids = FindIds(mods);
        _asked = [];
        foreach (var id in ids)
            foreach (bool isHd in Both)
                if (!Use(mods, id, isHd) && !_missing.Contains((id, isHd)))
                    _asked.Add((id, isHd));

        if (_asked.Count > 0)
        {
            State = $"reading {_asked.Count}, e.g. {_asked[0]}";
            _isPreparing = true;
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency; // Large pictures make it collect again and again. Beside the game, please
            _reading = Task.WhenAll(Both.Select(isHd => mods.ReadPictures(isHd, _asked.Where(x => x.IsHd == isHd).Select(x => x.Id), !IsHurried, _cancel.Token)));
            return;
        }

        State = "walls";
        if (!AreTilemapsReady())
            return;

        var card = TryResolve<ICardPictures>();
        var onTheirWay = card == null ? 0 : _pictures.Values.Concat(_tilemaps.Values).Where(x => x.IsOnCard && x.Visit == _visit).SelectMany(x => x.Textures).Count(x => !card.IsThere(x));
        State = onTheirWay == 0 ? "" : $"sending {onTheirWay}";
        if (onTheirWay == 0)
            GCSettings.LatencyMode = GCLatencyMode.Interactive; // Otherwise the memory would only be given back when there is hardly any left
        IsReady = onTheirWay == 0 || IsHurried; // What is shown and not there yet is sent at once then, and that is quicker than the pieces
        if (IsReady && !IsHurried && MakeRoom(0)) // Never what somebody waits for
            IsReady = !_hasNoRoom;
    }

    HashSet<AssetId> FindIds(IModApplier mods)
    {
        var e = new PicturesInUseEvent { IsAnnounced = !IsHurried };
        Raise(e);
        if (IsHurried) // Whoever waits only wants what he sees
            return e.Ids.Select(x => AssetId.FromUInt32(x.ToUInt32())).Where(x => !x.IsNone && HasTwo(mods, x)).ToHashSet();

        _always ??= new[] { AssetType.CoreGfx, AssetType.Slab, AssetType.ItemGfx, AssetType.TacticalGfx, AssetType.PartyInventoryGfx }.SelectMany(AssetMapping.Global.EnumerateAssetsOfType).ToList();
        foreach (var member in TryResolve<IParty>()?.StatusBarOrder ?? [])
            e.Ids.Add((AssetId)member.Effective.PortraitId);
        return e.Ids.Select(x => AssetId.FromUInt32(x.ToUInt32())).Concat(_always).Where(x => !x.IsNone && HasTwo(mods, x)).ToHashSet();
    }

    void TakeWhatWasRead(IModApplier mods)
    {
        if (_reading.IsCompletedSuccessfully)
        {
            for (int i = 0; i < 2; i++)
                foreach (var picture in _reading.Result[i].Values)
                    if (mods.GetPicture(picture.AssetId, i == 1) == null) // Otherwise somebody couldn't wait
                        mods.AddPicture(picture, i == 1);
        }
        else if (_reading.IsFaulted)
            Error($"Reading the pictures failed, they are read as they are needed: {_reading.Exception?.GetBaseException().Message}");

        if (!_reading.IsCanceled)
            foreach (var (id, isHd) in _asked)
                if (mods.GetPicture(id, isHd) is not { } picture || TextureOf(picture) == null)
                    _missing.Add((id, isHd));
        _reading = null;
    }

    /// <returns>False if it hasn't been read yet</returns>
    bool Use(IModApplier mods, AssetId id, bool isHd)
    {
        if (mods.GetPicture(id, isHd) is not { } picture || TextureOf(picture) is not { } texture)
            return false;

        if (!_pictures.TryGetValue((id, isHd), out var kept) || kept.Picture != picture)
        {
            if (kept != null)
                Drop(kept);

            _pictures[(id, isHd)] = kept = new Kept { Picture = picture, Bytes = texture.SizeInBytes, IsOnCard = !IsPartOfAnother(id) };
            if (kept.IsOnCard)
                TryResolve<ICardPictures>()?.Keep(texture);
        }

        kept.Visit = _visit;
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------- Walls and floors

    bool AreTilemapsReady()
    {
        Raise(new PrepareMapPicturesEvent());
        bool result = true;
        foreach (var (key, kept) in _tilemaps.Where(x => x.Value.Work != null).ToList())
        {
            if (!kept.Work.IsCompleted) result = false;
            else Finish(key, kept);
        }

        return result;
    }

    /// <summary>The threads are through with it</summary>
    /// <returns>False if it went wrong. Then it is gone, and whoever shows it puts it together himself, as if there were no store</returns>
    bool Finish(TilemapKey key, Kept kept)
    {
        var work = kept.Work;
        kept.Work = null;
        if (work.IsCompletedSuccessfully)
        {
            SendToCard(kept);
            return true;
        }

        Error($"The walls of {key.Map} can't be prepared, they are put together when they are needed: {work.Exception?.GetBaseException().Message}");
        _tilemaps.Remove(key);
        _missingTilemaps.Add(key);
        return false;
    }

    void SendToCard(Kept kept)
    {
        kept.Bytes = kept.Textures.Sum(x => (long)x.SizeInBytes);
        kept.IsOnCard = true;
        if (TryResolve<ICardPictures>() is { } card)
            foreach (var texture in kept.Textures)
                card.Keep(texture);
    }

    public bool HasTilemap(TilemapKey key) => _tilemaps.ContainsKey(key) || _missingTilemaps.Contains(key); // Not again and again
    public IExtrudedTilemap FindTilemap(TilemapKey key)
    {
        if (!_tilemaps.TryGetValue(key, out var kept))
            return null;

        if (kept.Work != null)
        {
            ((IAsyncResult)kept.Work).AsyncWaitHandle.WaitOne(); // Quicker than to begin anew. Its threads need nothing of this one
            if (!Finish(key, kept))
                return null;
        }

        kept.Visit = _visit;
        return kept.Tilemap;
    }

    public void AddTilemap(TilemapKey key, IExtrudedTilemap tilemap, bool prepare)
    {
        ArgumentNullException.ThrowIfNull(tilemap);
        if (Limit == 0 && !IsHurried || _tilemaps.ContainsKey(key))
            return;

        var kept = _tilemaps[key] = new Kept { Tilemap = tilemap, Visit = _visit, HasStandIns = key.IsHd && TryResolve<IModApplier>()?.HasDamaged == true };
        if (prepare)
        {
            var parts = PartsOf(tilemap).ToList();
            bool isQuiet = !IsHurried;
            kept.Cancel = new CancellationTokenSource();
            var options = new ParallelOptions { CancellationToken = kept.Cancel.Token };
            kept.Work = Task.Run(() => Parallel.ForEach(parts, options, x => QuietWork.Do(isQuiet, () => x.Prepare(options.CancellationToken))), options.CancellationToken);
        }
        else SendToCard(kept);
    }

    // ---------------------------------------------------------------------------------------------------------------- The ceiling

    /// <summary>Nobody finds it any more. If it is still being put together that ends as well, but nobody waits for the end: what there is of it goes away with the threads</summary>
    void Drop(Kept kept)
    {
        kept.Cancel?.Cancel();
        if (TryResolve<ICardPictures>() is { } card && kept.IsOnCard)
            foreach (var texture in kept.Textures)
                card.Forget(texture);
    }

    long DropWhere(Func<bool, Kept, bool> isGone)
    {
        long bytes = 0;
        var mods = TryResolve<IModApplier>();
        foreach (var (key, kept) in _pictures.Where(x => isGone(x.Key.IsHd, x.Value)).ToList())
        {
            Drop(kept);
            bytes += kept.Bytes;
            _pictures.Remove(key);
            mods?.ForgetPicture(key.Id, key.IsHd);
        }

        foreach (var (key, kept) in _tilemaps.Where(x => isGone(x.Key.IsHd, x.Value)).ToList())
        {
            Drop(kept);
            bytes += kept.Bytes;
            _tilemaps.Remove(key);
        }

        return bytes;
    }

    /// <summary>The pictures of the oldest maps go, until there is enough room. If that of this map alone is too much, the set that isn't shown goes as well</summary>
    /// <returns>True if something has gone</returns>
    bool MakeRoom(long needed)
    {
        long limit = Limit;
        if (limit == 0)
            return false;

        if (_pictures.Count > 0)
            _mostPerVisit = Math.Max(_mostPerVisit, _pictures.Values.Concat(_tilemaps.Values).Where(x => x.Visit >= _visit - 1).Sum(x => x.Bytes));

        long gone = 0, limitOnCard = LimitOnCard;
        bool isTooMuch() => MemoryOfProgram() - gone + needed > limit || BytesOnCard + needed > limitOnCard;
        if (isTooMuch() && !_hasCollected) // Perhaps it is only rubbish
        {
            _hasCollected = true;
            Raise(new GarbageCollectionEvent { IsThorough = true });
            gone = 0;
        }

        // Each map once, so it ends whatever happens
        foreach (int oldest in _pictures.Values.Concat(_tilemaps.Values).Select(x => x.Visit).Where(x => x < _visit).Distinct().Order().ToList())
        {
            if (!isTooMuch())
                break;
            gone += DropWhere((_, x) => x.Visit <= oldest);
        }

        if (needed == 0 && isTooMuch())
        {
            bool isHd = TryResolve<IModApplier>()?.IsHd == true;
            Info($"There is no room for the pictures of both sets: {MemoryOfProgram() >> 20} MB, {BytesOnCard >> 20} MB on the graphics card");
            gone += DropWhere((x, _) => x != isHd);
            _hasNoRoom = true;
        }

        if (gone > 0)
            Raise(new GarbageCollectionEvent { IsThorough = true });
        return gone > 0;
    }

    /// <summary>What couldn't be read, perhaps only for a moment, is read again on the next map, if it is needed there. Once for each map, so a file that is really damaged costs nothing worth mentioning</summary>
    void TryAgain()
    {
        _missing.Clear();
        _missingTilemaps.Clear();
        if (TryResolve<IModApplier>()?.TryDamagedAgain() is not { Count: > 0 } ids)
            return;

        StopReading(); // Its result would bring the same pictures back
        foreach (var id in ids)
            if (_pictures.Remove((id, true), out var picture))
                Drop(picture);

        foreach (var (key, kept) in _tilemaps.Where(x => x.Value.HasStandIns).ToList())
        {
            Drop(kept);
            _tilemaps.Remove(key);
        }
    }

    void StopReading()
    {
        _cancel.Cancel();
        _cancel.Dispose();
        _cancel = new CancellationTokenSource();
        _reading = null;
        _isPreparing = false;
        GCSettings.LatencyMode = GCLatencyMode.Interactive;
    }

    /// <summary>The set that isn't shown is not needed any more</summary>
    public void ForgetOthers()
    {
        var mods = TryResolve<IModApplier>();
        bool isHd = mods?.IsHd == true;
        DropWhere((x, _) => x != isHd);
        mods?.ForgetOthers(); // Also what came by another way
    }

    public bool KeepsBoth => Limit > 0 && !_hasNoRoom;

    void Clear()
    {
        foreach (var kept in _pictures.Values.Concat(_tilemaps.Values))
            Drop(kept);
        _pictures.Clear();
        _tilemaps.Clear();
        _missing.Clear();
        _missingTilemaps.Clear();
        StopReading();
        IsReady = false;
    }

    protected override void Unsubscribed()
    {
        Clear();
        base.Unsubscribed();
    }

    public void Dispose() => _cancel.Dispose();
}
