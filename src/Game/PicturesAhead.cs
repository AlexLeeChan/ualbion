using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Entities;
using UAlbion.Game.State;

namespace UAlbion.Game;

/// <summary>What is read in one go: at most a few pictures</summary>
/// <param name="There">These came next in the plan as well, but somebody else has read them already</param>
/// <param name="IsNear">Of the map where the party is, or of one that it leads to</param>
public sealed record PicturesAheadBatch(IReadOnlyCollection<AssetLoadResult> Pictures, IReadOnlyCollection<AssetId> There, bool IsNear, bool IsLast);

/// <summary>
/// In which order the HD pictures of the whole game are read beside the game: those of the map where the party is, or of the newest saved game, then those of the maps it leads to, and so on
/// from map to map, and at last everything else. Nothing of it needs the thread of the game, and only one thread at a time goes through a plan
/// </summary>
public sealed class PicturesAhead(IModApplier mods, IFileSystem disk, IPathResolver resolver)
{
    const int PicturesPerBatch = 16;
    static readonly MapId FirstMap = Base.Map.TorontoBegin;
    static readonly AssetType[] Always = [AssetType.CoreGfx, AssetType.Slab, AssetType.ItemGfx, AssetType.TacticalGfx, AssetType.PartyInventoryGfx, AssetType.Portrait, AssetType.PartyLargeGfx, AssetType.PartySmallGfx];
    readonly ConcurrentDictionary<MapId, (IReadOnlyList<AssetId> Pictures, IReadOnlyList<MapId> Next)> _maps = [];
    readonly HashSet<AssetId> _failed = [];

    PicturesAhead(PicturesAhead other, IModApplier mods, IFileSystem disk, IPathResolver resolver) : this(mods, disk, resolver) => _maps = other._maps;

    /// <summary>Threads that nobody waits for any more can still have this one. The new one tries what has failed again, and knows the maps</summary>
    public PicturesAhead Renew() => new(this, mods, disk, resolver);

    /// <summary>Not while something is being read</summary>
    public bool HasFailed(AssetId id) => _failed.Contains(id);

    /// <summary>What counts more than everything else there: the pictures of this map, of the maps it leads to, and what every game needs</summary>
    public Task<IReadOnlySet<AssetId>> FindNear(MapId start, CancellationToken token) => Task.Run(IReadOnlySet<AssetId> () =>
    {
        var result = new HashSet<AssetId>();
        QuietWork.Do(true, () =>
        {
            foreach (var (id, _) in Plan(start).TakeWhile(x => x.IsNear))
            {
                token.ThrowIfCancellationRequested();
                QuietWork.WaitWhilePaused(token);
                result.Add(id);
            }
        });
        return result;
    }, token);

    /// <param name="start">None: where the newest saved game is, or where the game begins</param>
    public IEnumerable<(AssetId Id, bool IsNear)> Plan(MapId start)
    {
        if (start.IsNone)
            start = FindNewest() ?? FirstMap;

        var done = new HashSet<AssetId>();
        IEnumerable<(AssetId, bool)> news(IEnumerable<AssetId> ids, bool isNear) => ids.Where(done.Add).Where(mods.IsInHd).Select(x => (x, isNear));
        foreach (var x in news(Find(start).Pictures, true)) yield return x;
        foreach (var x in news(Always.SelectMany(AssetMapping.Global.EnumerateAssetsOfType), true)) yield return x;

        foreach (var (map, distance) in ByDistance(start, x => Find(x).Next).Concat(AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => ((MapId)x, int.MaxValue))))
            foreach (var x in news(Find(map).Pictures, distance <= 1)) yield return x;

        foreach (var x in news(Enum.GetValues<AssetType>().Where(IsPicture).SelectMany(AssetMapping.Global.EnumerateAssetsOfType), false)) yield return x;
    }

    static bool IsPicture(AssetType x) => x is >= AssetType.AutomapGfx and <= AssetType.WallOverlay and not AssetType.FontGfx;

    /// <summary>The maps that can be reached, the next ones first. Each once</summary>
    public static IEnumerable<(MapId Map, int Distance)> ByDistance(MapId start, Func<MapId, IEnumerable<MapId>> next)
    {
        var seen = new HashSet<MapId> { start };
        var queue = new Queue<(MapId, int)>([(start, 0)]);
        while (queue.TryDequeue(out var x))
        {
            yield return x;
            foreach (var map in next(x.Item1).Where(y => !y.IsNone && seen.Add(y)))
                queue.Enqueue((map, x.Item2 + 1));
        }
    }

    MapId? FindNewest()
    {
        foreach (var (place, _) in SavedGameList.Read(disk, resolver, false).Take(3)) // One can be damaged
        {
            try
            {
                using var s = AlbionSerdes.CreateReader(disk.OpenRead(SavedGameList.GetPath(resolver, place)));
                if (SavedGame.ReadMap(s) is { IsNone: false } map)
                    return map;
            }
            catch (Exception e) when (!CoreUtil.IsCriticalException(e)) { } // Whoever loads it is told
        }

        return null;
    }

    // None of these come from the cache or go there: there they belong to the game, which changes some of them
    (IReadOnlyList<AssetId> Pictures, IReadOnlyList<MapId> Next) Find(MapId id) => _maps.GetOrAdd(id, _ =>
    {
        try { return mods.LoadAsset(id) is BaseMapData map ? (Find(map), map.Events.Select(x => x.Event).OfType<TeleportEvent>().Select(x => x.MapId).Distinct().ToList()) : ([], []); }
        catch (Exception e) when (!CoreUtil.IsCriticalException(e)) { return ([], []); } // Whoever goes there is told
    });

    List<AssetId> Find(BaseMapData map)
    {
        var result = new HashSet<IAssetId>();
        if (map is MapData3D map3d && mods.LoadAsset(map3d.LabDataId) is LabyrinthData labyrinth)
            MapPictures.Add(result, labyrinth);
        MapPictures.Add(result, map);
        MapPictures.AddFights(result, map, x => mods.LoadAsset(x) as MonsterGroup, x => mods.LoadAsset(x) as CharacterSheet);
        return result.Select(x => AssetId.FromUInt32(x.ToUInt32())).Where(x => !x.IsNone).ToList();
    }

    /// <summary>For each map that this one leads to: the pictures that are there already get its colours</summary>
    /// <param name="goesOn">There is still room, and the party hasn't gone on</param>
    public Task Colour(MapId start, Func<bool> goesOn, CancellationToken token) => Task.Run(() => QuietWork.Do(true, () =>
    {
        var common = mods.LoadAsset(AssetId.From(Base.Palette.Common)) as AlbionPalette;
        foreach (var next in Find(start).Next.Where(x => !x.IsNone && x != start))
        {
            if (common == null || mods.LoadAsset(next) is not MapData3D map || mods.LoadAsset(map.PaletteId) is not AlbionPalette palette)
                continue;

            palette.SetCommonPalette(common); // It is our own copy
            var colours = new PictureColours(palette, next);
            foreach (var id in Find(next).Pictures.Where(PictureColours.DependsOnMap))
            {
                token.ThrowIfCancellationRequested();
                QuietWork.WaitWhilePaused(token);
                if (!goesOn()) return;
                if (mods.GetPicture(id, true)?.Asset is ITexture picture) colours.Of(picture);
            }
        }
    }), token);

    /// <summary>The next pictures of the plan that nobody has yet, read by threads that leave the time to everybody else</summary>
    public Task<PicturesAheadBatch> Read(IEnumerator<(AssetId Id, bool IsNear)> plan, CancellationToken token) => Task.Run(async () =>
    {
        var ids = new List<AssetId>();
        var there = new List<AssetId>();
        bool isNear = false, isLast = false;
        QuietWork.Do(true, () =>
        {
            while (ids.Count < PicturesPerBatch && !isLast)
            {
                token.ThrowIfCancellationRequested();
                QuietWork.WaitWhilePaused(token);
                if (!plan.MoveNext()) isLast = true;
                else if (mods.GetPicture(plan.Current.Id, true) != null) there.Add(plan.Current.Id);
                else if (!_failed.Contains(plan.Current.Id))
                {
                    if (ids.Count == 0) isNear = plan.Current.IsNear;
                    ids.Add(plan.Current.Id);
                }
            }
        });

        var pictures = await mods.ReadPictures(true, ids, true, token);
        var failed = ids.Where(x => !pictures.TryGetValue(x, out var picture) || picture.Asset is not (ITexture or ITileGraphics)).ToList();
        _failed.UnionWith(failed);
        return new PicturesAheadBatch([.. pictures.Values.Where(x => !failed.Contains(x.AssetId))], there, isNear, isLast);
    }, token);
}
