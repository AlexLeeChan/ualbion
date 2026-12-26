using System;

namespace UAlbion.Core.Visual;

[Flags]
public enum DungeonTileFlags : uint
{
    TextureTypeFloor = 0x0,
    TextureTypeCeiling = 0x1,
    TextureTypeWall = 0x2,
    TextureTypeMask = TextureTypeCeiling | TextureTypeWall,

    UsePalette = 0x4,
    RedTint = 0x10,
    GreenTint = 0x20,
    BlueTint = 0x40,
    Transparent = 0x80,
    NoTexture = 0x100,
    FloorUnshaded = 0x200, // Doesn't fade into the distance, see DepthShading
    CeilingUnshaded = 0x400,
    WallUnshaded = 0x800,

    // The block is drawn from inside: only these sides, and only when they face away. Through a window one sees the opposite side as well
    BackNorth = 0x1000,
    BackSouth = 0x2000,
    BackWest = 0x4000,
    BackEast = 0x8000,
    BackMask = BackNorth | BackSouth | BackWest | BackEast,

    IndexMask = 0xffff0000 // Place in the map, row by row. Added by EtmWindow, because every pass has its own order
}

/// <summary>What is brighter on a field: nothing, the floor and the wall, or only the parts of the wall that are marked as a thing</summary>
public enum DungeonTileHighlight : byte { None, Everything, Thing }
