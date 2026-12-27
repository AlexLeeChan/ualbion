using System;
using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>How far the party can look, talk and reach on 3D maps (3D_SEL.C)</summary>
public static class Reach3D
{
    // In cm, so it depends on the size of the fields how many of them that is
    public const int Examine = 8 * 512;
    public const int Talk = 6 * 512;
    public const int Touch = 4 * 512;
    const TriggerTypes Hands = TriggerTypes.Manipulate | TriggerTypes.UseItem | TriggerTypes.Take;

    /// <summary>In whole fields, rounded down, but given in cm</summary>
    public static int Distance((int X, int Y) party, (int X, int Y) target, int fieldSize)
    {
        double dx = target.X - party.X, dy = target.Y - party.Y;
        return (int)Math.Sqrt(dx * dx + dy * dy) * fieldSize;
    }

    /// <summary>Why something can't be done from here, or null</summary>
    public static Base.SystemText? GetObstacle(TriggerTypes deed, int distance, bool isBlocked)
    {
        int limit = (deed & Hands) != 0 ? Touch : (deed & TriggerTypes.TalkTo) != 0 ? Talk : Examine;
        if (distance > limit)
            return Base.SystemText.MapPopup_TooFarAway2;

        return isBlocked && (deed & Hands) != 0 ? Base.SystemText.MapPopup_Blocked2 : null;
    }

    /// <summary>What is written while the mouse is on something: the first thing that isn't possible</summary>
    public static Base.SystemText? GetHint(TriggerTypes possible, int distance, bool isBlocked)
    {
        if ((possible & TriggerTypes.Examine) != 0 && distance > Examine) return Base.SystemText.MapPopup_TooFarAway;
        if ((possible & TriggerTypes.TalkTo) != 0 && distance > Talk) return Base.SystemText.MapPopup_TooFarAwayToTalkTo;
        if ((possible & Hands) == 0) return null;
        if (distance > Touch) return Base.SystemText.MapPopup_TooFarAwayToTouch;
        return isBlocked ? Base.SystemText.MapPopup_Blocked : null;
    }
}
