using System;
using System.Numerics;
using UAlbion.Game.Entities.Map3D;

namespace UAlbion.Game.Input;

public enum View3DZone
{
    None,
    Forward,
    Back,
    TurnLeft,
    TurnRight,
    StrafeLeft,
    StrafeRight,
    ForwardLeft,
    ForwardRight,
    BackLeft,
    BackRight,
    Left90,
    Right90,
    Left180,
    Right180,
    LookUp,
    LookDown,
    StatusBar
}

/// <summary>
/// What the mouse does in the 3D view, depending on where it is (Get_3D_mouse_state and Mouse_move_3D). The view is divided
/// into three columns, and into four rows of 10, 50, 20 and 20 %:
/// <code>
/// forwards + left | forwards   | forwards + right
/// turn left       | forwards   | turn right
/// step left       | (nothing)  | step right
/// back + left     | backwards  | back + right
/// </code>
/// The farther from the middle, the faster. The four corners and two short stretches in the middle of the upper and lower edge
/// are buttons for turning and looking.
/// </summary>
public static class View3DZones
{
    const int Width = DungeonCamera.ViewWidth;
    const int Height = DungeonCamera.ViewHeight;
    const int Column = Width / 3;
    const int CornerSize = 20;
    const int LookWidth = Width / 10; // To both sides
    const int LookHeight = 2;
    const int TurnRow = Height / 10;
    const int SideRow = Height * 6 / 10;
    const int BackRow = Height - Height * 2 / 10;

    // Compared with the arrow keys, right at the edge
    const float Forwards = 230 / 166.0f;
    const float Backwards = 150 / 100.0f;
    const float Sideways = 100 / 67.0f;
    const float Turning = 60 / 40.0f;

    static readonly View3DZone[] Zones =
    [
        View3DZone.ForwardLeft, View3DZone.Forward, View3DZone.ForwardRight,
        View3DZone.TurnLeft, View3DZone.Forward, View3DZone.TurnRight,
        View3DZone.StrafeLeft, View3DZone.None, View3DZone.StrafeRight,
        View3DZone.BackLeft, View3DZone.Back, View3DZone.BackRight
    ];

    public static bool IsButton(View3DZone zone) => zone is >= View3DZone.Left90 and <= View3DZone.StatusBar;

    /// <summary>For somebody who holds the button to walk</summary>
    public static View3DZone Find(Vector2 position)
    {
        if (position.Y >= Height)
            return View3DZone.StatusBar;

        int column = position.X < Column ? 0 : position.X < Width - Column ? 1 : 2;
        int row = position.Y < TurnRow ? 0 : position.Y < SideRow ? 1 : position.Y < BackRow ? 2 : 3;
        return Zones[row * 3 + column];
    }

    /// <summary>For somebody who hasn't pressed the button yet</summary>
    public static View3DZone FindWithCorners(Vector2 position)
    {
        var (x, y) = (position.X, position.Y);
        bool isTop = y < CornerSize, isBottom = y is >= Height - CornerSize and < Height;
        if (x < CornerSize)
        {
            if (isTop) return View3DZone.Left90;
            if (isBottom) return View3DZone.Left180;
        }
        else if (x is >= Width / 2 - LookWidth and < Width / 2 + LookWidth)
        {
            if (y < LookHeight) return View3DZone.LookUp;
            if (y is >= Height - LookHeight and < Height) return View3DZone.LookDown;
        }
        else if (x >= Width - CornerSize)
        {
            if (isTop) return View3DZone.Right90;
            if (isBottom) return View3DZone.Right180;
        }

        return Find(position);
    }

    /// <summary>In multiples of what the arrow keys do</summary>
    public static (Vector2 Velocity, float Yaw) GetMovement(View3DZone zone, Vector2 position)
    {
        const float forwardsEnd = Height * 60 / 100;
        float left = MathF.Max(0, (Column - position.X) / Column);
        float right = MathF.Max(0, (position.X - (Width - Column)) / Column);
        float forwards = MathF.Max(0, (forwardsEnd - position.Y) / forwardsEnd) * Forwards;
        float backwards = MathF.Max(0, (position.Y - BackRow) / (Height - BackRow)) * Backwards;
        float turn = (right - left) * Turning;

        return zone switch
        {
            View3DZone.Forward => (new Vector2(0, forwards), 0),
            View3DZone.ForwardLeft or View3DZone.ForwardRight => (new Vector2(0, forwards), turn),
            View3DZone.TurnLeft or View3DZone.TurnRight => (Vector2.Zero, turn),
            View3DZone.StrafeLeft or View3DZone.StrafeRight => (new Vector2((right - left) * Sideways, 0), 0),
            View3DZone.Back => (new Vector2(0, -backwards), 0),
            View3DZone.BackLeft or View3DZone.BackRight => (new Vector2(0, -backwards), turn),
            _ => (Vector2.Zero, 0)
        };
    }
}
