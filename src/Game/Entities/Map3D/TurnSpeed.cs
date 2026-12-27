using System;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>How fast the party turns in 3D when the player wants it to, with the keys or the mouse. Walking, people and what events do stay as they are</summary>
public enum TurnSpeed
{
    Normal, // As in the original
    Faster,
    Fastest
}

public static class TurnSpeeds
{
    static readonly float[] Scales = [1, 1.5f, 2];

    public static TurnSpeed Read(int setting) => (TurnSpeed)Math.Clamp(setting, 0, (int)TurnSpeed.Fastest);
    public static TurnSpeed Next(TurnSpeed speed) => (TurnSpeed)(((int)speed + 1) % ((int)TurnSpeed.Fastest + 1));
    public static float GetScale(int setting) => Scales[(int)Read(setting)];
}
