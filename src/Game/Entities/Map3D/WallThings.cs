using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// Which of the pictures on a wall is what one can do something with: the door, the lever, the plate, and not the stones around it. Nothing in the data says
/// it, but they tell it: every wall has a sign for the drawn map, and there are signs for doors, and what hangs on walls with nothing to do is decoration.
/// </summary>
public static class WallThings
{
    const byte ClosedDoor = 9;
    const byte OpenDoor = 10;

    /// <returns>For each wall of the labyrinth the pictures that are things. None: it is the whole wall, or nobody can tell</returns>
    public static IReadOnlyList<IReadOnlySet<int>> Find(LabyrinthData labyrinth, MapData3D map, TriggerTypes deeds)
    {
        ArgumentNullException.ThrowIfNull(labyrinth);
        ArgumentNullException.ThrowIfNull(map);

        var balance = new Dictionary<SpriteId, int>(); // On how many more walls with something to do than on others
        for (int i = 0; i < map.Width * map.Height; i++)
        {
            int wall = map.GetWall(i) - 1;
            if (wall < 0 || wall >= labyrinth.Walls.Count || labyrinth.Walls[wall] is not { } info)
                continue;

            int step = map.GetZone(i) is { Node: not null } zone && (zone.Trigger & deeds) != 0 ? 1 : -1;
            foreach (var picture in info.Overlays.Select(x => x.SpriteId).Distinct())
                balance[picture] = balance.GetValueOrDefault(picture) + step;
        }

        return labyrinth.Walls.Select(x => Find(x, balance)).ToList();
    }

    static HashSet<int> Find(Wall wall, Dictionary<SpriteId, int> balance)
    {
        if (wall == null)
            return [];

        var pictures = wall.Overlays.Select((x, i) => (Picture: x, Index: i)).Where(x => !x.Picture.SpriteId.IsNone).ToList();
        if (wall.AutoGfxType is not (ClosedDoor or OpenDoor))
            return pictures.Where(x => balance.GetValueOrDefault(x.Picture.SpriteId) >= 0).Select(x => x.Index).ToHashSet();

        // A door stands on the floor. Beside it there may be posts. If there is none, it is painted on the wall, and the pictures are windows, lamps and signs
        var door = pictures
            .Where(x => x.Picture.YOffset + x.Picture.Height >= wall.Height - 1 && 2 * x.Picture.Width >= wall.Width)
            .OrderByDescending(x => x.Picture.Width)
            .Take(1);
        return door.Select(x => x.Index).ToHashSet();
    }
}
