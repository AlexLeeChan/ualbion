using System;
using SerdesNet;

namespace UAlbion.Formats.Assets.Save;

public class NpcMoveState
{
    public const ushort None = 0xffff;
    public ushort Flags { get; set; }
    public ushort X1 { get; set; }
    public ushort Y1 { get; set; }
    public ushort Angle1 { get; set; }
    public ushort X2 { get; set; }
    public ushort Y2 { get; set; }
    public Direction Direction { get; set; }
    byte UnusedD { get; set; } // Unused upper 8 bytes of direction
    public ushort SlideDirection { get; set; } = None; // For the way around obstacles, see IMovementState
    public ushort WayBack { get; set; } = None;
    public ushort TravelMode { get; set; } // 0 on foot. The same as NpcState.NoClip
    public ushort Number { get; set; } // Of the person on this map
    public ushort Posture { get; set; } // SitMode

    public static NpcMoveState Serdes(NpcMoveState ms, ISerdes s)
    {
        ArgumentNullException.ThrowIfNull(s);

        ms ??= new NpcMoveState();
        s.Begin("NpcMoveState");
        ms.Flags = s.UInt16(nameof(Flags), ms.Flags); // 0
        ms.X1 = s.UInt16(nameof(X1), ms.X1); // 2
        ms.Y1 = s.UInt16(nameof(Y1), ms.Y1); // 4
        ms.Angle1 = s.UInt16(nameof(Angle1), ms.Angle1); // 6
        ms.X2 = s.UInt16(nameof(X2), ms.X2); // 8
        ms.Y2 = s.UInt16(nameof(Y2), ms.Y2); // A
        ms.Direction = s.EnumU8(nameof(Direction), ms.Direction); // C
        ms.UnusedD = s.UInt8(nameof(UnusedD), ms.UnusedD); // D
        ms.SlideDirection = s.UInt16(nameof(SlideDirection), ms.SlideDirection); // E
        ms.WayBack = s.UInt16(nameof(WayBack), ms.WayBack); // 10
        ms.TravelMode = s.UInt16(nameof(TravelMode), ms.TravelMode); // 12
        ms.Number = s.UInt16(nameof(Number), ms.Number); // 14
        ms.Posture = s.UInt16(nameof(Posture), ms.Posture); // 16
        s.End();
        return ms;
    }

    public void Reset()
    {
        Flags = 0;
        X1 = 0;
        Y1 = 0;
        Angle1 = 0;
        X2 = 0;
        Y2 = 0;
        Direction = Direction.East;
        SlideDirection = None;
        WayBack = None;
        TravelMode = 0;
        Number = 0;
        Posture = 0;
    }
}