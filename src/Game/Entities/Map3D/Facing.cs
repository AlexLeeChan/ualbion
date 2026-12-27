using System;
using System.Numerics;
using UAlbion.Formats;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// Conversion between the directions of the map and the camera. X grows to the east and Z to the south. The camera
/// looks north at yaw zero, and a growing yaw turns it to the left.
/// </summary>
public static class Facing
{
    public static float ToYaw(Direction direction) => (4 - (int)direction & 3) * MathF.PI / 2;

    public static Direction FromLookDirection(Vector3 look)
    {
        double angle = Math.Atan2(look.X, -look.Z); // Clockwise from north
        int quadrant = (int)Math.Round(angle / (Math.PI / 2), MidpointRounding.AwayFromZero);
        return (Direction)(quadrant + 4 & 3);
    }
}
