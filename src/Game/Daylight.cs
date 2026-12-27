using System;

namespace UAlbion.Game;

/// <summary>
/// How light it is in the open, by the hour (Get_target_map_blending_percentage): 200 is the day, 100 the night with its own colours, and
/// below that they fade towards black.
/// </summary>
public static class Daylight
{
    public const int Full = 200;
    const int Night = 100;

    /// <summary>On flat maps, for every 75 seconds of the game</summary>
    public const int ChangePerStep = 8;

    /// <summary>The first change of the evening and the last of the morning</summary>
    public static int At(int hour) => hour switch
    {
        < 4 or > 21 => 50,
        < 9 => 75 + (hour - 4) * 25,
        > 16 => Full - (hour - 16) * 25,
        _ => Full
    };

    /// <summary>For the shaders: 0 = day, 1 = night, 2 = black. Without colours for the night nothing happens until it gets darker</summary>
    public static float Blend(int daylight, bool hasNightColours) => daylight < Night
        ? 1 + (Night - Math.Max(daylight, 0)) / 100.0f
        : hasNightColours ? (Full - daylight) / 100.0f : 0;
}
