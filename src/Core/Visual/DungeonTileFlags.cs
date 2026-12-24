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
    Highlight = 0x8,
    RedTint = 0x10,
    GreenTint = 0x20,
    BlueTint = 0x40,
    Transparent = 0x80,
    NoTexture = 0x100,
    FloorUnshaded = 0x200, // Doesn't fade into the distance, see DepthShading
    CeilingUnshaded = 0x400,
    WallUnshaded = 0x800,

    IndexMask = 0xffff0000 // Place in the map, row by row. Added by EtmWindow, because every pass has its own order
}