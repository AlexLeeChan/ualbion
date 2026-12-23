using System;
using SerdesNet;

namespace UAlbion.Formats.Assets.Save;

/// <summary>
/// The exact position of the party on a 3D map. The original goes by this and not by the tile coordinates when it
/// loads a game, so it has to be filled in for saves that are to be continued there.
/// </summary>
public class View3DState
{
    const int DefaultCameraHeight = 165;
    const int AngleSteps = 16384; // For a full circle

    public ushort FractionX { get; private set; }
    public uint X { get; private set; } // In cm, from the west
    public ushort FractionZ { get; private set; }
    public uint Z { get; private set; } // In cm, from the south
    public uint CameraAngle { get; private set; } // 16.16 fixed point, counter-clockwise from the north
    public ushort CameraHeight { get; private set; }
    public ushort HorizonY { get; private set; }

    /// <param name="tileX">Tile coordinates, the first tile is number 1</param>
    /// <param name="tileY">Same, counted from the north</param>
    /// <param name="mapHeight">Number of tiles from north to south</param>
    /// <param name="tileSize">In cm</param>
    /// <param name="direction">Where the party is looking</param>
    /// <param name="horizonY">Taken from the labyrinth data</param>
    public static View3DState Build(int tileX, int tileY, int mapHeight, int tileSize, Direction direction, ushort horizonY) => new()
    {
        X = (uint)((tileX - 1) * tileSize + tileSize / 2),
        Z = (uint)((mapHeight - tileY) * tileSize + tileSize / 2),
        CameraAngle = (uint)(-(int)direction * (AngleSteps / 4) & AngleSteps - 1) << 16,
        CameraHeight = DefaultCameraHeight,
        HorizonY = horizonY
    };

    public static View3DState Serdes(SerdesName _, View3DState v, ISerdes s)
    {
        ArgumentNullException.ThrowIfNull(s);
        v ??= new View3DState();
        v.FractionX = s.UInt16(nameof(FractionX), v.FractionX);
        v.X = s.UInt32(nameof(X), v.X);
        v.FractionZ = s.UInt16(nameof(FractionZ), v.FractionZ);
        v.Z = s.UInt32(nameof(Z), v.Z);
        v.CameraAngle = s.UInt32(nameof(CameraAngle), v.CameraAngle);
        v.CameraHeight = s.UInt16(nameof(CameraHeight), v.CameraHeight);
        v.HorizonY = s.UInt16(nameof(HorizonY), v.HorizonY);
        return v;
    }
}
