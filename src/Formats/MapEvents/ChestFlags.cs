using System;

namespace UAlbion.Formats.MapEvents;

[Flags]
public enum ChestFlags : byte
{
    None = 0,
    /// <summary>Things that lie around. There is no lock, nothing can be put back, and it is gone when everything has been taken</summary>
    JunkPile = 1,
    /// <summary>What belongs to a junk pile happens again when it is empty</summary>
    Repeats = 2,
}
