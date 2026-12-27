using UAlbion.Formats.Assets.Sheets;

namespace UAlbion.Game.Combat;

/// <summary>What the conditions of somebody forbid in a fight. A paralysed magician can still use a wand, for example.</summary>
public static class CombatConditions
{
    /// <summary>Acts without being asked</summary>
    public const PlayerConditions OutOfControl = PlayerConditions.Panicking | PlayerConditions.Insane;

    /// <summary>Doesn't count any more when it comes to the end of the fight</summary>
    public const PlayerConditions Lost = PlayerConditions.Unconscious | PlayerConditions.Insane;

    public const PlayerConditions NoFlight = PlayerConditions.Unconscious | PlayerConditions.Paralysed | PlayerConditions.Asleep;
    public const PlayerConditions NoMove = NoFlight | PlayerConditions.Fleeing;
    public const PlayerConditions NoAttack = NoMove | PlayerConditions.Panicking;
    public const PlayerConditions NoMagic = NoAttack | PlayerConditions.Irritated | PlayerConditions.Insane;

    public static PlayerConditions Forbidding(CombatAction action) => action switch
    {
        CombatAction.Move => NoMove,
        CombatAction.Melee or CombatAction.Ranged => NoAttack,
        CombatAction.Retreat => NoFlight,
        CombatAction.CastSpell => NoMagic,
        CombatAction.UseItem => OutOfControl,
        _ => 0
    };
}
