using System;
using System.Collections.Generic;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// Which fields the party gets to know when it comes to a new one (Update_automap). It looks from the field behind it, up to
/// ten fields far into the direction it is facing: within a right angle to both sides, or within a quarter of the
/// compass when it looks along a diagonal. Its look spreads from field to field, but not through walls, and not diagonally past
/// the corner of one. Walls next to a field it can see are noted as well, those that only touch it with a corner are not.
/// </summary>
public static class Exploration
{
    public const int Depth = 10;

    // Clockwise from the north
    static readonly (int X, int Y)[] Directions = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];

    /// <summary>Eighth of the compass, 0 = north, clockwise</summary>
    public static int Octant(float yaw)
    {
        int octant = (int)MathF.Floor(-yaw / (MathF.PI / 4) + 0.5f);
        return (octant % 8 + 8) % 8;
    }

    /// <param name="partyX">Where the party is</param>
    /// <param name="partyY">Same, counted from the north</param>
    /// <param name="octant">Where it is looking, see <see cref="Octant"/></param>
    /// <param name="blocksSight">Is there an opaque wall? Not asked for fields outside of the map</param>
    /// <param name="isInside">Is it a field of the map?</param>
    public static IEnumerable<(int X, int Y)> Look(int partyX, int partyY, int octant, Func<int, int, bool> blocksSight, Func<int, int, bool> isInside)
    {
        ArgumentNullException.ThrowIfNull(blocksSight);
        ArgumentNullException.ThrowIfNull(isInside);

        var (aheadX, aheadY) = Directions[octant];
        var start = (X: partyX - aheadX, Y: partyY - aheadY);
        var seen = new HashSet<(int, int)> { start };
        var todo = new Queue<(int X, int Y)>([start]);

        bool isVisible(int x, int y) => IsInView(x - start.X, y - start.Y, aheadX, aheadY) && isInside(x, y);

        while (todo.TryDequeue(out var field))
        {
            for (int d = 0; d < 8; d += 2)
            {
                int x = field.X + Directions[d].X, y = field.Y + Directions[d].Y;
                if (isVisible(x, y) && seen.Add((x, y)) && !blocksSight(x, y))
                    todo.Enqueue((x, y));
            }

            for (int d = 1; d < 8; d += 2)
            {
                int x = field.X + Directions[d].X, y = field.Y + Directions[d].Y;
                if (isVisible(x, y) && !seen.Contains((x, y)) && !blocksSight(x, y)
                    && !isWall(x, field.Y) && !isWall(field.X, y))
                {
                    seen.Add((x, y));
                    todo.Enqueue((x, y));
                }
            }
        }

        return seen;
        bool isWall(int x, int y) => isVisible(x, y) && blocksSight(x, y);
    }

    static bool IsInView(int dx, int dy, int aheadX, int aheadY)
    {
        if (dx <= -Depth || dy <= -Depth || dx > Depth || dy > Depth)
            return false; // The original doesn't look at the outermost row to the north and the west

        if (aheadX == 0) return dy * aheadY >= Math.Abs(dx);
        if (aheadY == 0) return dx * aheadX >= Math.Abs(dy);
        return dx * aheadX >= 0 && dy * aheadY >= 0;
    }
}
