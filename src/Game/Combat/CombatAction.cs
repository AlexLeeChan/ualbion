namespace UAlbion.Game.Combat;

/// <summary>What somebody does in a round of combat. The numbers are those of the original.</summary>
public enum CombatAction : ushort
{
    None = 0,
    /// <summary>Walk to a free square</summary>
    Move = 1,
    /// <summary>Strike at one of the eight squares around</summary>
    Melee = 2,
    /// <summary>Shoot or throw at any square</summary>
    Ranged = 3,
    /// <summary>Leave the fight, only possible in the row furthest away from the enemy</summary>
    Retreat = 4,
    CastSpell = 5,
    /// <summary>Use the magic of an item</summary>
    UseItem = 6
}
