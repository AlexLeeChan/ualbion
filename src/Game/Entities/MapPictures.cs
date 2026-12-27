using System;
using System.Linq;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities;

static class MapPictures
{
    /// <summary>Whoever goes about there wants to fight. Those of the event chains only come with their fight</summary>
    public static void AddFights(PicturesInUseEvent e, BaseMapData map, IAssetManager assets)
    {
        ArgumentNullException.ThrowIfNull(e);
        var groups = map.Npcs.Where(x => x != null && x.Id.Type == AssetType.MonsterGroup && !x.Id.IsNone).Select(x => (MonsterGroupId)x.Id).Distinct().ToList();
        if (groups.Count == 0)
            return;

        if (!map.CombatBackgroundId.IsNone)
            e.Ids.Add((AssetId)map.CombatBackgroundId);
        foreach (var monster in groups.Select(assets.LoadMonsterGroup).Where(x => x != null).SelectMany(x => x.Grid).Where(x => !x.IsNone).Distinct())
            if (assets.LoadSheet(monster)?.Monster is { CombatGfx: { IsNone: false } picture })
                e.Ids.Add((AssetId)picture);
    }
}
