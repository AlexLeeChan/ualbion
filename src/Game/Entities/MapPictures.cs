using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Config;
using UAlbion.Api;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities;

static class MapPictures
{
    /// <summary>Whoever goes about there wants to fight. Those of the event chains only come with their fight</summary>
    public static void AddFights(ISet<IAssetId> ids, BaseMapData map, Func<MonsterGroupId, MonsterGroup> loadGroup, Func<SheetId, CharacterSheet> loadSheet)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var groups = map.Npcs.Where(x => x != null && x.Id.Type == AssetType.MonsterGroup && !x.Id.IsNone).Select(x => (MonsterGroupId)x.Id).Distinct().ToList();
        if (groups.Count == 0)
            return;

        if (!map.CombatBackgroundId.IsNone)
            ids.Add((AssetId)map.CombatBackgroundId);
        foreach (var monster in groups.Select(loadGroup).Where(x => x != null).SelectMany(x => x.Grid).Where(x => !x.IsNone).Distinct())
            if (loadSheet(monster)?.Monster is { CombatGfx: { IsNone: false } picture })
                ids.Add((AssetId)picture);
    }

    /// <summary>The walls, the floors, what stands about, and the sky</summary>
    public static void Add(ISet<IAssetId> ids, LabyrinthData labyrinth)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(labyrinth);
        foreach (var wall in labyrinth.Walls.Where(x => x != null))
            foreach (var id in wall.Overlays.Select(x => (AssetId)x.SpriteId).Prepend(wall.SpriteId))
                ids.Add(id);
        foreach (var floor in labyrinth.FloorAndCeilings.Where(x => x != null)) ids.Add((AssetId)floor.SpriteId);
        foreach (var thing in labyrinth.Objects.Where(x => x != null)) ids.Add((AssetId)thing.Id);
        ids.Add((AssetId)labyrinth.BackgroundId);
    }

    /// <summary>The ground of a map in 2D, and its people. In 3D they are among the things of the labyrinth</summary>
    public static void Add(ISet<IAssetId> ids, BaseMapData map)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (map is not MapData2D map2d)
            return;

        ids.Add((AssetId)map2d.TilesetId.ToTilesetGfx());
        foreach (var npc in map2d.Npcs)
            if (npc is { SpriteOrGroup.IsNone: false })
                ids.Add(npc.SpriteOrGroup);
    }
}
