using System.Numerics;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Game.Entities;

namespace UAlbion.Game.Audio;

/// <summary>Where the sounds of places are, and how far one can hear them (SOUND_Update_located_sound_effects)</summary>
public static class SoundPlacement
{
    /// <summary>In the coordinates of the camera</summary>
    public static Vector3 Locate(IMap map, float tileX, float tileY)
    {
        if (map == null)
            return new Vector3(tileX, tileY, 0);

        return map.MapType == MapType.ThreeD
            ? new Vector3((tileX + 0.5f) * map.TileSize.X, map.BaseCameraHeight, (tileY + 0.5f) * map.TileSize.Z)
            : new Vector3(tileX * map.TileSize.X, tileY * map.TileSize.Y, 0);
    }

    /// <summary>They get quieter evenly up to 12 fields in 3D and 20 in 2D. Beyond that there is silence</summary>
    public static float RangeOf(IMap map) => map == null ? 20 : map.TileSize.X * (map.MapType == MapType.ThreeD ? 12 : 20);
}
