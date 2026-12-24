using UAlbion.Api.Settings;
using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Game;

/// <summary>
/// How fast time goes by. The original has two main loops with a clock of their own (M2_MainLoop, M3_MainLoop): on 2D maps every
/// picture counts the same, on those with large figures twice as much as on those with small ones. In 3D the ticks count.
/// </summary>
public static class GameTime
{
    public const int SecondsPerStep = 75; // Of the game. Something happens on the map with every step

    /// <summary>The original shows at most 20 pictures per second in 2D. In 3D it depends on the PC, we take the same number.</summary>
    public const int PicturesPerSecond = 20;

    /// <summary>In 3D every picture counts for one more tick than it has taken (Update_display).</summary>
    public const int TicksPerSecondIn3D = 60 + PicturesPerSecond;

    /// <summary>Seconds of the game per real second</summary>
    public static IVar<float> Speed(MapType map) => map switch
    {
        MapType.ThreeD => V.Game.Time.SpeedIn3D,
        MapType.TwoDOutdoors => V.Game.Time.SpeedOutdoors,
        _ => V.Game.Time.SpeedIndoors
    };
}
