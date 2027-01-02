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
using UAlbion.Game.Entities;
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

    /// <summary>Reads what this map needs and nobody has yet, by several threads. The game waits for it, but not as long as if it read one after the other</summary>
    void Fetch(BaseMapData map);
}

/// <summary>
/// Keeps the HD pictures and those of the original, so that the switch only has to exchange them. Whatever is in use on this map is there in both sets a moment after the map:
/// read by other threads, sent to the graphics card in small pieces. Those of former maps stay as long as there is room, the oldest go first (V.User.Gameplay.HdMemory).
/// From the start of the program on it also reads the HD pictures of all other maps, during the intro as well, see PicturesAhead. These are only in the memory, not on the card. They
/// come when there is nothing else to do, and are the first to go
/// </summary>
public sealed class PictureStore : GameServiceComponent<IPictureStore>, IPictureStore, IDisposable
{
    const float SecondsUntilQuiet = 1; // After a map has come
    const float SecondsBetweenLooks = 0.25f; // Has something else come onto the screen?
    const float SecondsToCollect = 3; // Beside the game, before it is known whether there really is no room
    const int VisitAhead = -10; // Nobody has seen it yet
    const long LeastReserve = 256L << 20; // Of the memory, for all the rest that comes while one plays
    const int Slack = 8; // This part of the memory stays free, so that not every map has to make room: giving it back to Windows takes half a second
    const long MostOnCard = 3072L << 20;

    sealed class Kept
    {
        public AssetLoadResult Picture;
        public IExtrudedTilemap Tilemap;
        public Task Work; // Until it is put together. Its threads only have these pictures, and nobody else has them until then
        public CancellationTokenSource Cancel; // Of that work
        public long Bytes;
        public bool IsOnCard;
        public ITexture Shown; // The same picture with the colours of the place, if it needs others there
        public bool HasStandIns; // Walls: perhaps an HD picture of them couldn't be read
        public int Visit; // The number of the map on which it was used last
        public int Order; // Of what was read ahead
        public bool IsNear; // For the map where the party is, or one that it leads to
        public IEnumerable<ITexture> Textures => Tilemap != null ? PartsOf(Tilemap) : [Shown ?? TextureOf(Picture)];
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
    readonly List<(ITexture Picture, PictureColours Colours)> _uncoloured = []; // They are there, but not with the colours of this place yet
    Task _colouring;
    CancellationTokenSource _cancel = new();
    int _visit;
    float _sinceMap;
    float _sinceLook;
    long _mostPerVisit; // Room for the next map
    bool _hasNoRoom; // Not even for this map alone
    bool _hasCollected; // Once for each map, one could notice it
    PicturesAhead _ahead;
    IEnumerator<(AssetId Id, bool IsNear)> _plan;
    Task<PicturesAheadBatch> _readingAhead;
    CancellationTokenSource _cancelAhead = new();
    bool _isPlanOver;
    Task<IReadOnlySet<AssetId>> _findingNear; // Before anything has to go. Not before the first picture is read: that is the one somebody could be waiting for
    IReadOnlySet<AssetId> _near = new HashSet<AssetId>();
    bool _isNearKnown; // False: these are of a map before
    bool _isPlanNear; // The plan is still at these
    bool _hasMissed; // Somebody else had it, and it was gone before we could keep it
    bool _hasAll; // Every picture there is
    bool _hasCollectedAhead;
    bool _isColouredAhead;
    Task _colouringAhead;
    volatile bool _hasRoomForColours; // Worked out by the thread of the game alone, as it asks for everything that is kept
    float _pauseAhead;
    long _credit; // What has gone for something nearer, and Windows doesn't know it yet
    int _order;
    bool _hasNoColours; // Something went wrong with them on this map
    bool _isLooking; // For the garbage collector
    bool _isPreparing; // Something of the other set has been asked for since the last end of it

    public PictureStore()
    {
        On<EngineUpdateEvent>(e =>
        {
            QuietWork.Resume();
            _sinceMap += e.DeltaSeconds;
            _sinceLook += e.DeltaSeconds;
            ReadAhead(e.DeltaSeconds);
            UpdateLatency();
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
        On<UnloadMapEvent>(_ =>
        {
            QuietWork.Pause(); // Until the next picture of the game: now the player waits
            TryAgain();
        });
        After<LoadMapEvent>(_ =>
        {
            (_sinceMap, _hasNoRoom, _hasCollected, IsReady, _hasNoColours) = (0, false, false, false, false);
            _visit++;
            MakeRoom(_mostPerVisit, true); // Nobody notices the moment here
            BeginPlan(); // The maps that this one leads to are the next ones now
        });
        On<LanguageChangedEvent>(_ => StopAhead());
        On<ReloadAssetsEvent>(e =>
        {
            if (!e.KeepsPictures) Clear();
        });
    }

    /// <summary>What Windows says that the program has. Tests say something else, all of them are one program</summary>
    public static Func<long> MemoryOfProgram { get; set; } = () => Environment.WorkingSet;

    /// <summary>The part of it that is free inside of the program. As of the last time garbage was collected</summary>
    public static Func<long> Rubbish { get; set; } = () => GC.GetGCMemoryInfo() is var x ? Math.Max(0, x.TotalCommittedBytes - x.HeapSizeBytes + x.FragmentedBytes) : 0;

    /// <summary>How much the PC has. Tests say something else</summary>
    public static Func<long> MemoryOfPc { get; set; } = () => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    /// <summary>The PC has hardly any left, whoever has it. As of the last time garbage was collected, and while pictures are read that is always a moment ago</summary>
    public static Func<bool> IsPcFull { get; set; } = () => GC.GetGCMemoryInfo() is { HighMemoryLoadThresholdBytes: > 0 } x && x.MemoryLoadBytes >= x.HighMemoryLoadThresholdBytes;

    /// <summary>In MB. A quarter of the memory, and at most what everything there is needs</summary>
    public static int AutomaticLimit(long memoryOfPc) => (int)Math.Clamp(memoryOfPc / 4 >> 20, 1024, 6144);

    long Limit => (ReadVar(V.User.Gameplay.HdMemory) is var x and >= 0 ? x : (long)AutomaticLimit(MemoryOfPc())) << 20;
    long LimitOnCard => Math.Min(TryResolve<ICardPictures>() is { Capacity: > 0 } card ? Math.Min(Limit, card.Capacity / 2) : Limit, MostOnCard);

    /// <summary>All HD pictures of the game are read beside it. Off in tests</summary>
    public bool IsReadingAhead { get; init; }
    public string StateAhead { get; private set; } = ""; // For the harness
    public long BytesOnCard => _pictures.Values.Concat(_tilemaps.Values).Where(x => x.IsOnCard).Sum(x => x.Bytes);
    public string State { get; private set; } = ""; // For the harness: what is still to come
    public int MapCount => _pictures.Values.Concat(_tilemaps.Values).Select(x => x.Visit).Where(x => x != VisitAhead).Distinct().Count();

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

        if (_colouring != null)
        {
            if (!_colouring.IsCompleted)
                return;
            if (_colouring.IsFaulted)
                TellAboutColours(_colouring);
            _hasNoColours |= _colouring.IsFaulted;
            _colouring = null;
        }

        var ids = FindIds(mods);
        _asked = [];
        _uncoloured.Clear();
        foreach (var id in ids)
            foreach (bool isHd in Both)
                if (!Use(mods, id, isHd) && !_missing.Contains((id, isHd)))
                    _asked.Add((id, isHd));

        if (_asked.Count > 0)
        {
            State = $"reading {_asked.Count}, e.g. {_asked[0]}";
            _isPreparing = true;
            _isLooking = true;
            UpdateLatency();
            _reading = Task.WhenAll(Both.Select(isHd => mods.ReadPictures(isHd, _asked.Where(x => x.IsHd == isHd).Select(x => x.Id), !IsHurried, _cancel.Token)));
            return;
        }

        if (_uncoloured.Count > 0 && !_hasNoColours)
        {
            State = $"colours of {_uncoloured.Count}";
            bool isQuiet = !IsHurried;
            var (wanted, token) = (_uncoloured.ToList(), _cancel.Token);
            _colouring = Task.Run(() => PictureColours.Prepare(wanted, isQuiet, token), token);
            return;
        }

        State = "walls";
        if (!AreTilemapsReady())
            return;

        var card = TryResolve<ICardPictures>();
        var onTheirWay = card == null ? 0 : _pictures.Values.Concat(_tilemaps.Values).Where(x => x.IsOnCard && x.Visit == _visit).SelectMany(x => x.Textures).Count(x => !card.IsThere(x));
        State = onTheirWay == 0 ? "" : $"sending {onTheirWay}";
        if (onTheirWay == 0)
            _isLooking = false;
        UpdateLatency();
        IsReady = onTheirWay == 0 || IsHurried; // What is shown and not there yet is sent at once then, and that is quicker than the pieces
        if (IsReady && !IsHurried && MakeRoom(0, false)) // Never what somebody waits for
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

        if (!_pictures.TryGetValue((id, isHd), out var kept) || !ReferenceEquals(kept.Picture, picture)) // The cache only keeps it as long as we have the same object
        {
            if (kept != null)
                Drop(kept);

            _pictures[(id, isHd)] = kept = new Kept { Picture = picture, Bytes = texture.SizeInBytes };
        }

        kept.Visit = _visit;
        var colours = isHd ? ColoursOf(id, TryResolve<IMapManager>()?.Current?.MapData as BaseMapData) : PictureColours.AsTheyAre;
        if (colours.Find(texture) is not { } shown)
        {
            _uncoloured.Add((texture, colours));
            if (!_hasNoColours) return true; // Not onto the card yet
            shown = texture;
        }

        if (IsPartOfAnother(id) || kept.IsOnCard && ReferenceEquals(kept.Shown ?? texture, shown))
            return true;

        var card = TryResolve<ICardPictures>();
        if (kept.IsOnCard) // With the colours of another map
            card?.Forget(kept.Shown ?? texture);
        (kept.IsOnCard, kept.Shown) = (true, shown); // Until now perhaps only the memory had it
        card?.Keep(shown);
        return true;
    }

    /// <summary>With which colours will it be shown on this map, or in a fight there?</summary>
    PictureColours ColoursOf(AssetId id, BaseMapData map)
    {
        if (map == null || !ReadVar(V.User.Gameplay.HdMapColours))
            return PictureColours.AsTheyAre;

        switch (id.Type)
        {
            case var _ when PictureColours.DependsOnMap(id):
                return new PictureColours(Assets.LoadPalette(map.PaletteId), map.Id);

            case AssetType.MonsterGfx:
                if (TryResolve<Combat.ICombatManager>()?.IsFighting == true)
                    return new PictureColours(TryResolve<Core.Visual.IPaletteManager>()?.Day, MapId.None);
                if (map.CombatBackgroundId.IsNone)
                    return PictureColours.AsTheyAre;
                PaletteId palette = Assets.GetAssetProperty(Combat.CombatManager.AtHour(map.CombatBackgroundId, TryResolve<IGameState>()?.Time.Hour), Config.Properties.AssetProps.Palette);
                return palette.IsNone ? PictureColours.AsTheyAre : new PictureColours(Assets.LoadPalette(palette), MapId.None);

            default:
                return PictureColours.AsTheyAre;
        }
    }

    /// <summary>Large pictures make it collect again and again. Beside the game, please. Not always: otherwise the memory would only be given back when there is hardly any left</summary>
    void UpdateLatency()
    {
        var wanted = _isLooking || _readingAhead != null ? GCLatencyMode.SustainedLowLatency : GCLatencyMode.Interactive;
        if (GCSettings.LatencyMode != wanted)
            GCSettings.LatencyMode = wanted;
    }

    public void Fetch(BaseMapData map)
    {
        if (TryResolve<IModApplier>() is not { IsHd: true } mods) // Those of the original are small
            return;

        var ids = new HashSet<IAssetId>();
        if (map is MapData3D map3d && Assets.LoadLabyrinthData(map3d.LabDataId) is { } labyrinth)
            MapPictures.Add(ids, labyrinth);
        MapPictures.Add(ids, map);
        var colours = ids.Select(x => AssetId.FromUInt32(x.ToUInt32())).Where(x => !x.IsNone && HasTwo(mods, x)).ToDictionary(x => x, x => ColoursOf(x, map));
        var wanted = colours.Keys.Where(x => mods.GetPicture(x, true) == null).ToList();
        using var _ = LoadTimes.Of("waiting for the pictures");
        if (wanted.Count >= 2)
            foreach (var picture in mods.ReadPictures(true, wanted, false, CancellationToken.None, x => colours[x.AssetId].Of(TextureOf(x))).GetAwaiter().GetResult().Values) // Its threads need nothing of this one
                mods.AddPicture(picture, true);

        // Beside what the map does meanwhile. Whoever needs one that isn't ready waits for this one alone, or does it himself. The walls and floors are needed first
        var pictures = colours.OrderBy(x => !IsPartOfAnother(x.Key))
            .Select(x => (Picture: mods.GetPicture(x.Key, true) is { } picture ? TextureOf(picture) : null, Colours: x.Value))
            .Where(x => x.Picture != null && x.Colours.Find(x.Picture) == null).ToList();
        LetColouringGo(); // The party was quicker than that of the last map
        if (pictures.Count == 0)
            return;

        var token = _cancel.Token;
        _colouring = Task.Run(() => PictureColours.Prepare(pictures, false, token), token); // Look tells if it went wrong
    }

    void TellAboutColours(Task work) => Error($"The colours of the pictures can't be prepared, that is done when they are needed: {work.Exception?.GetBaseException().Message}");

    /// <summary>Nobody looks at it any more, but if it goes wrong it is told</summary>
    void LetColouringGo()
    {
        _colouring?.ContinueWith(TellAboutColours, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        _colouring = null;
    }

    // ---------------------------------------------------------------------------------------------------------------- Everything else

    void BeginPlan()
    {
        (_plan, _isPlanOver, _isPlanNear, _hasCollectedAhead, _credit, _findingNear, _isNearKnown, _hasMissed) = (null, false, true, false, 0, null, false, false);
        _isColouredAhead = false;
        if (!_hasAll) StateAhead = "begins";
    }

    bool IsNearMissing(IModApplier mods) => _isPlanNear && _near.Any(x => mods.GetPicture(x, true) == null && !_ahead.HasFailed(x));

    void ReadAhead(float seconds)
    {
        if (!IsReadingAhead || TryResolve<IModApplier>() is not { HasHd: true } mods)
            return;

        if (_colouringAhead is { IsCompleted: false })
            _hasRoomForColours = HasRoomForColours();

        if (_readingAhead != null)
        {
            if (!_readingAhead.IsCompleted)
                return;
            TakeAhead(mods);
        }

        if (_findingNear != null)
        {
            if (!_findingNear.IsCompleted)
                return;
            TakeNear();
        }

        _pauseAhead -= seconds;
        if (!KeepsBoth || IsHurried || _reading is { IsCompleted: false } || _pauseAhead > 0 || !ReadVar(V.User.Gameplay.HdGraphics))
            return;

        _ahead ??= new PicturesAhead(mods, Resolve<IFileSystem>(), Resolve<IPathResolver>());
        ColourAhead();
        _plan ??= _ahead.Plan(MapOfPlan).GetEnumerator();
        if (_hasAll || _isPlanOver) // Whoever needs room later looks at the marks
        {
            if (!_isNearKnown) _findingNear = _ahead.FindNear(MapOfPlan, _cancelAhead.Token);
        }
        else if (HasRoomAhead())
            _readingAhead = _ahead.Read(_plan, _cancelAhead.Token);
    }

    /// <summary>What the maps next to this one need is there: now with the colours that it has there, too</summary>
    void ColourAhead()
    {
        if (_isColouredAhead || !(_hasAll || _isPlanOver || !_isPlanNear) || TryResolve<IMapManager>()?.Current is not { } current || !ReadVar(V.User.Gameplay.HdMapColours))
            return;

        _isColouredAhead = true;
        _hasRoomForColours = HasRoomForColours();
        int visit = _visit;
        _colouringAhead = _ahead.Colour(current.MapId, () => visit == _visit && _hasRoomForColours, _cancelAhead.Token);
        _colouringAhead.ContinueWith(x => Error($"The colours for the next maps can't be prepared: {x.Exception?.GetBaseException().Message}"), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    bool HasRoomForColours() => !IsPcFull() && MemoryOfProgram() < Limit;

    MapId MapOfPlan => TryResolve<IMapManager>()?.Current?.MapId ?? MapId.None;

    void TakeNear()
    {
        var work = _findingNear;
        (_findingNear, _isNearKnown) = (null, true);
        if (!work.IsCompletedSuccessfully)
            StopPlan(work);

        _near = work.IsCompletedSuccessfully ? work.Result : new HashSet<AssetId>();
        foreach (var (key, kept) in _pictures)
            kept.IsNear = key.IsHd && _near.Contains(key.Id);
    }

    void StopPlan(Task work)
    {
        if (work.IsFaulted)
            Error($"Reading the pictures ahead has ended, they are read as they are needed: {work.Exception?.GetBaseException().Message}");
        _isPlanOver = true;
    }

    /// <summary>Whoever has read it: without this the cache lets go of it as soon as nobody has asked for it for a while</summary>
    void KeepAhead(AssetLoadResult picture)
    {
        var key = (picture.AssetId, true);
        if (_pictures.TryGetValue(key, out var old))
        {
            if (ReferenceEquals(old.Picture, picture))
                return;
            Drop(old); // E.g. of another language
        }

        _pictures[key] = new Kept { Picture = picture, Bytes = TextureOf(picture).SizeInBytes, Visit = VisitAhead, Order = _order++, IsNear = _near.Contains(picture.AssetId) };
    }

    void TakeAhead(IModApplier mods)
    {
        var work = _readingAhead;
        _readingAhead = null;
        bool isOld = _plan == null; // The party has gone somewhere else meanwhile, and there is a new one
        if (!work.IsCompletedSuccessfully)
        {
            if (!isOld) StopPlan(work);
            return;
        }

        foreach (var picture in work.Result.Pictures)
        {
            if (mods.GetPicture(picture.AssetId, true) is { } other) // Somebody couldn't wait
            {
                if (TextureOf(other) != null) KeepAhead(other);
                continue;
            }

            mods.AddPicture(picture, true);
            KeepAhead(picture);
            _credit = Math.Max(0, _credit - TextureOf(picture).SizeInBytes);
        }

        foreach (var id in work.Result.There)
            if (mods.GetPicture(id, true) is not { } picture) _hasMissed = true;
            else if (TextureOf(picture) != null) KeepAhead(picture);

        if (isOld)
            return;
        _isPlanNear = work.Result.IsNear;
        _isPlanOver = work.Result.IsLast;
        _hasAll = _isPlanOver && !_hasMissed;
        if (_hasAll)
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, false); // What has been needed to unpack them, about as much again. Beside the game
        DescribeAhead(_hasAll ? "all" : "reading");
    }

    void DescribeAhead(string what) => StateAhead = $"{what}: {_pictures.Values.Count(x => x.Visit == VisitAhead)} pictures, {_pictures.Values.Where(x => x.Visit == VisitAhead).Sum(x => x.Bytes) >> 20} MB";

    /// <summary>If there is none for something near, something far makes room for it. Otherwise that is all until the next map</summary>
    bool HasRoomAhead()
    {
        long needed = Math.Max(LeastReserve, _mostPerVisit) + Limit / Slack;
        bool isFull = MemoryOfProgram() is var used && (used > Limit || used - Rubbish() + needed > Limit);
        if (_credit > 0 || !isFull && !IsPcFull())
            return true;

        if (!_hasCollectedAhead) // Perhaps it is only rubbish
        {
            _hasCollectedAhead = true;
            _pauseAhead = SecondsToCollect;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, false);
            return false;
        }

        if (isFull && !_isNearKnown) // Otherwise something could go that is needed next
        {
            _findingNear = _ahead.FindNear(MapOfPlan, _cancelAhead.Token);
            return false;
        }

        if (isFull && IsNearMissing(Resolve<IModApplier>()) && DropAhead(needed, x => !x.IsNear) is > 0 and var gone)
        {
            _credit = gone;
            return true;
        }

        _isPlanOver = true;
        DescribeAhead("no room for more");
        return false;
    }

    /// <summary>What was read last goes first, and what is near last</summary>
    long DropAhead(long bytes, Func<Kept, bool> canGo)
    {
        long gone = 0;
        foreach (var (key, kept) in _pictures.Where(x => x.Value.Visit == VisitAhead && canGo(x.Value)).OrderBy(x => x.Value.IsNear).ThenByDescending(x => x.Value.Order).ToList())
        {
            if (gone >= bytes)
                break;
            gone += kept.Bytes;
            _pictures.Remove(key);
            TryResolve<IModApplier>()?.ForgetPicture(key.Id, key.IsHd);
            _hasAll = false;
        }

        return gone;
    }

    void StopAhead(bool knowsMaps = true)
    {
        _cancelAhead.Cancel();
        _cancelAhead.Dispose();
        _cancelAhead = new CancellationTokenSource();
        (_readingAhead, _findingNear, _ahead, _hasAll) = (null, null, knowsMaps ? _ahead?.Renew() : null, false); // The threads still have the old ones
        BeginPlan();
        StateAhead = "";
        UpdateLatency();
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
            _hasAll = false;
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
    bool MakeRoom(long needed, bool isBetweenMaps)
    {
        long limit = Limit;
        if (limit == 0)
            return false;

        if (_pictures.Count > 0)
            _mostPerVisit = Math.Max(_mostPerVisit, _pictures.Values.Concat(_tilemaps.Values).Where(x => x.Visit != VisitAhead && x.Visit >= _visit - 1).Sum(x => x.Bytes));

        // What the program could use again without asking Windows doesn't count, otherwise pictures would go for nothing
        long gone = 0, limitOnCard = LimitOnCard;
        bool isMemoryFull() => MemoryOfProgram() - Rubbish() - gone + needed > limit;
        bool isCardFull() => BytesOnCard + needed > limitOnCard;
        if (isMemoryFull() && !isBetweenMaps && !_hasCollected) // Perhaps nobody has them any more. Beside the game, as one would notice it. The next look is soon enough
        {
            _hasCollected = true;
            _sinceLook = SecondsBetweenLooks - SecondsToCollect;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, false);
            return false;
        }

        if (isMemoryFull())
            gone += DropAhead(MemoryOfProgram() - Rubbish() + needed - limit + limit / Slack, _ => true);

        // Each map once, so it ends whatever happens
        foreach (int oldest in _pictures.Values.Concat(_tilemaps.Values).Select(x => x.Visit).Where(x => x != VisitAhead && x < _visit).Distinct().Order().ToList())
        {
            bool isFull = isMemoryFull();
            if (!isFull && !isCardFull())
                break;
            if (!isFull && IsReadingAhead) // They are needed again if the party comes back
                TakeFromCard(oldest);
            gone += DropWhere((_, x) => x.Visit != VisitAhead && x.Visit <= oldest);
        }

        if (needed == 0 && (isMemoryFull() || isCardFull()))
        {
            bool isHd = TryResolve<IModApplier>()?.IsHd == true;
            Info($"There is no room for the pictures of both sets: {MemoryOfProgram() >> 20} MB, {BytesOnCard >> 20} MB on the graphics card");
            gone += DropWhere((x, _) => x != isHd);
            _hasNoRoom = true;
        }

        // Windows only gets it back with a pause of up to half a second, so never while somebody plays, and only if it is worth it
        if (isBetweenMaps && MemoryOfProgram() + needed > limit && Rubbish() + gone >= limit / Slack)
            Raise(new GarbageCollectionEvent { IsThorough = true });
        return gone > 0;
    }

    /// <summary>The HD pictures of a former map are only in the memory from now on, like those that nobody has seen yet</summary>
    void TakeFromCard(int visit)
    {
        foreach (var (key, kept) in _pictures.Where(x => x.Key.IsHd && x.Value.Visit != VisitAhead && x.Value.Visit <= visit))
        {
            if (kept.IsOnCard)
                TryResolve<ICardPictures>()?.Forget(kept.Shown ?? TextureOf(kept.Picture));
            (kept.IsOnCard, kept.Shown, kept.Visit, kept.Order, kept.IsNear) = (false, null, VisitAhead, _order++, _near.Contains(key.Id));
        }
    }

    /// <summary>What couldn't be read, perhaps only for a moment, is read again on the next map, if it is needed there. Once for each map, so a file that is really damaged costs nothing worth mentioning</summary>
    void TryAgain()
    {
        _missing.Clear();
        _missingTilemaps.Clear();
        if (TryResolve<IModApplier>()?.TryDamagedAgain() is not { Count: > 0 } ids)
            return;

        StopReading(); // Its result would bring the same pictures back
        StopAhead(); // And so would this one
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
        LetColouringGo();
        _isPreparing = false;
        _isLooking = false;
        UpdateLatency();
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
        _near = new HashSet<AssetId>();
        StopAhead(false);
    }

    protected override void Unsubscribed()
    {
        Clear();
        base.Unsubscribed();
    }

    public void Dispose()
    {
        _cancel.Dispose();
        _cancelAhead.Dispose();
    }
}
