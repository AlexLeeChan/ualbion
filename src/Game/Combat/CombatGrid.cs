using System;
using System.Numerics;
using UAlbion.Formats.Assets.Save;

namespace UAlbion.Game.Combat;

/// <summary>
/// The 30 squares of the battlefield, counted from the back row of the monsters (0-5) to the last row of the party (24-29).
/// A set of squares is a number with one bit for each.
/// </summary>
public static class CombatGrid
{
    public const int Columns = SavedGame.CombatColumns;
    public const int Rows = SavedGame.CombatRows;
    public const int Size = Columns * Rows;
    public const int LastRow = Rows - 1;

    /// <summary>The party stands in the last two rows, the monsters in the first four. The one in between is open to both.</summary>
    public const uint PartyArea = 0x3ffc0000;
    public const uint MonsterArea = 0x00ffffff;

    const int SpeedPerStep = 30;
    const int MaxSteps = 3;

    public static int Row(int tile) => tile / Columns;
    public static int Column(int tile) => tile % Columns;
    public static uint Bit(int tile) => tile is >= 0 and < Size ? 1u << tile : 0;
    public static bool Contains(uint squares, int tile) => (squares & Bit(tile)) != 0;
    public static uint RowOf(int tile) => 0x3fu << (Row(tile) * Columns);

    /// <summary>How far somebody can walk in one round.</summary>
    public static int Steps(int speed) => Math.Clamp(speed / SpeedPerStep, 1, MaxSteps);

    /// <summary>All squares at most this many steps away, a diagonal step counts as one. Without the square itself.</summary>
    public static uint Around(int tile, int steps = 1)
    {
        uint result = 0;
        for (int other = 0; other < Size; other++)
        {
            int distance = Math.Max(Math.Abs(Row(other) - Row(tile)), Math.Abs(Column(other) - Column(tile)));
            if (distance > 0 && distance <= steps)
                result |= Bit(other);
        }

        return result;
    }

    /// <summary>One of the squares, every one with the same chance. -1 if there is none.</summary>
    public static int Pick(uint squares, IRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        int count = BitOperations.PopCount(squares);
        return count == 0 ? -1 : MonsterAi.PickRandomSetBit(squares, random.Generate(count));
    }
}
