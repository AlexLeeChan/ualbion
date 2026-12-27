using System;
using System.Collections.Generic;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>Straight lines from one field to another, for looking and reaching (Bresenham, with the rounding of the original)</summary>
public static class FieldLine
{
    /// <summary>
    /// The fields in between, without the last one. Optionally with the first one, but then the last one in between is missing:
    /// the original looks at the fields before every step there, and stops one step early.
    /// </summary>
    public static IEnumerable<(int X, int Y)> Between((int X, int Y) from, (int X, int Y) to, bool includeStart = false)
    {
        int width = Math.Abs(to.X - from.X), height = Math.Abs(to.Y - from.Y);
        int stepX = Math.Sign(to.X - from.X), stepY = Math.Sign(to.Y - from.Y);
        bool isWide = width > height;
        int length = Math.Max(width, height), slope = Math.Min(width, height);
        int rest = length / 2;
        var (x, y) = from;
        for (int i = 1; i < length; i++)
        {
            if (includeStart)
                yield return (x, y);

            rest += slope;
            if (rest > length)
            {
                rest -= length;
                if (isWide) y += stepY; else x += stepX;
            }

            if (isWide) x += stepX; else y += stepY;

            if (!includeStart)
                yield return (x, y);
        }
    }

    /// <summary>Is there something in between that one can't walk through (Check_if_line_in_3D_map_is_blocked)?</summary>
    public static bool IsBlocked(ICollisionManager detector, (int X, int Y) from, (int X, int Y) to, int collisionClass)
    {
        ArgumentNullException.ThrowIfNull(detector);
        foreach (var (x, y) in Between(from, to))
            if (detector.IsTileBlocked(x, y, collisionClass))
                return true;

        return false;
    }
}
