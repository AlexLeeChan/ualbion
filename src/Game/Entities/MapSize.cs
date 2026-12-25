using System;

namespace UAlbion.Game.Entities;

/// <summary>How large 2D maps are seen. The interface always has the size of the screen, and in the original maps are as large as the interface</summary>
public enum MapSize
{
    Small,
    Medium,
    Original
}

public static class MapSizes
{
    const int LeastPixels = 2; // Of the window for one of the map. In older versions it was always so

    public static MapSize Read(int setting) => (MapSize)Math.Clamp(setting, 0, (int)MapSize.Original);
    public static MapSize Next(MapSize size) => (MapSize)(((int)size + 1) % ((int)MapSize.Original + 1));

    /// <summary>
    /// Pixels of the window for one of the map. On a screen with 1920 x 1080 these are 2, 3 and 4.5, on others as much of the interface. In the picture of the game,
    /// which is drawn larger (see GameWindow), it is always a whole number, so all squares are equally large.
    /// </summary>
    public static float GetMagnification(MapSize size, int guiScale, int oversampling)
    {
        int ninths = size switch { MapSize.Small => 4, MapSize.Medium => 6, _ => 9 };
        int drawn = Math.Max((guiScale * ninths * 2 + 9) / 18, Math.Min(guiScale, LeastPixels * oversampling));
        return Math.Max(1, drawn) / (float)oversampling;
    }
}
