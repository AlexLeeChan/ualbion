using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Base;

namespace UAlbion.Game.Combat;

/// <summary>
/// The things that fly when somebody shoots or throws. The number of the kind stands in the data of the ammunition (or of
/// the weapon if it is thrown itself). There are different pictures for flying away from the party and towards it,
/// and for both sides.
/// </summary>
/// <param name="Speed">Distance per step, there are 20 steps per second</param>
public sealed record CombatProjectile(CombatGfx AwayRight, CombatGfx AwayLeft, CombatGfx BackRight, CombatGfx BackLeft, int Speed)
{
    public const float Scale = 1.5f;
    public const int StepsPerSecond = 20;

    static readonly CombatProjectile[] Kinds =
    [
        new(CombatGfx.Arrow2Away, CombatGfx.ArrowGreenUp, CombatGfx.ArrowGreenDown, CombatGfx.Arrow2Towards, 10),
        new(CombatGfx.Arrow1Away, CombatGfx.ArrowRedUp, CombatGfx.ArrowRedDown, CombatGfx.Arrow1Towards, 10),
        new(CombatGfx.CrystalAxe, CombatGfx.CrystalAxe, CombatGfx.CrystalAxe, CombatGfx.CrystalAxe, 10),
        new(CombatGfx.DaggerAway, CombatGfx.DaggerUp, CombatGfx.DaggerDown, CombatGfx.DaggerTowards, 10),
        new(CombatGfx.RedSpotAway, CombatGfx.RedSpot4, CombatGfx.RedSpot3, CombatGfx.RedSpotTowards, 15),
        new(CombatGfx.GreenMissileDown, CombatGfx.GreenMissileTowards, CombatGfx.GreenMissileDown, CombatGfx.GreenMissileTowards, 15),
        new(CombatGfx.SmallRock1, CombatGfx.SmallRock1, CombatGfx.SmallRock1, CombatGfx.SmallRock1, 7),
        new(CombatGfx.SmallRock2, CombatGfx.SmallRock2, CombatGfx.SmallRock2, CombatGfx.SmallRock2, 7),
        new(CombatGfx.BoltGreenAway, CombatGfx.BoltGreenUp, CombatGfx.BoltGreenDown, CombatGfx.BoltGreenTowards, 12),
        new(CombatGfx.BoltOrangeAway, CombatGfx.BoltRedUp, CombatGfx.BoltRedDown, CombatGfx.BoltOrangeTowards, 12)
    ];

    public static IReadOnlyList<CombatProjectile> All => Kinds;

    /// <summary>An unknown kind looks like the first one, nobody should lose a fight over a picture.</summary>
    public static CombatProjectile Get(int kind) => kind >= 0 && kind < Kinds.Length ? Kinds[kind] : Kinds[0];

    /// <param name="depth">How far it flies away from the viewer, negative if it comes closer</param>
    /// <param name="isToTheLeft">The direction on the screen, which can differ from that on the battlefield</param>
    public CombatGfx Picture(float depth, bool isToTheLeft) => depth >= 0
        ? isToTheLeft ? AwayLeft : AwayRight
        : isToTheLeft ? BackLeft : BackRight;

    public int StepsFor(Vector3 way) => Math.Max(1, (int)(way.Length() / Speed));
}
