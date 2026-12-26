using System;
using System.Diagnostics.CodeAnalysis;

namespace UAlbion.Core.Visual;

[Flags]
[SuppressMessage("", "CA2217")]
public enum EtmTileFlags : uint
{
    FloorBackAndForth = 1,
    CeilingBackAndForth = 1 << 1,
    WallBackAndForth = 1 << 2,
    Translucent = 1 << 3,
    FloorUnshaded = 1 << 4,
    Highlight = 1 << 5, // #65: brighten interactable tiles
    CeilingUnshaded = 1 << 6,
    WallUnshaded = 1 << 7,
    HighlightThing = 1 << 8, // Only the parts of the wall that are things, a door or a lever

    TranslucentColorMask = 0xff000000
}