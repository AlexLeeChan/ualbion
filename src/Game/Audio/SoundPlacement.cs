using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Game.Audio;

/// <summary>How far one can hear the sounds of places and people, in fields (M2_ModInit, M3_ModInit)</summary>
public static class SoundPlacement
{
    public static float RangeOf(MapType type) => type == MapType.ThreeD ? 12 : 20;
}
