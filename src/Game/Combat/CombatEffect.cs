namespace UAlbion.Game.Combat;

/// <summary>What magic does to somebody for some rounds</summary>
public enum CombatEffect
{
    Accelerated, // Twice as many attacks
    Frozen, // Can't do anything
    Dazzled, // Blind
    Berserk // Stronger and more skilful, see RageBonus
}

/// <summary>What rage adds: half of what somebody has himself, without the things he wears</summary>
public sealed record RageBonus(int Strength, int CloseCombat, int RangedCombat, int Critical, int Damage)
{
    public static RageBonus None { get; } = new(0, 0, 0, 0, 0);
}
