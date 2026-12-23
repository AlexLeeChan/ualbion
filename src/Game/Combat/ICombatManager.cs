namespace UAlbion.Game.Combat;

public interface ICombatManager
{
    /// <summary>From the start of the fight until everything after it is settled, e.g. who leads the party</summary>
    bool IsFighting { get; }
}
