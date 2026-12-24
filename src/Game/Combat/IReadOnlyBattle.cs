using System.Collections.Generic;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

public interface IReadOnlyBattle
{
    /// <summary>Everybody who took part from the beginning, also those who have left</summary>
    IReadOnlyList<ICombatParticipant> Mobs { get; }
    ICombatParticipant GetTile(int x, int y);
    ICombatParticipant GetTile(int tileIndex);
    int GetLifePoints(ICombatParticipant participant);
    int GetSpellPoints(ICombatParticipant participant);

    /// <summary>The conditions of the sheet, and those that magic causes for a few rounds</summary>
    Formats.Assets.Sheets.PlayerConditions GetConditions(ICombatParticipant participant);

    /// <summary>What somebody will do in the next round. Never null.</summary>
    CombatOrder GetOrder(ICombatParticipant participant);

    /// <summary>The text that explains why somebody can't do this now, or null if he can.</summary>
    Base.SystemText? GetObstacle(ICombatParticipant participant, CombatAction action);

    bool HasTrap(int tileIndex);

    /// <summary>What somebody lost with the last hit of the last round. 0 as soon as the player gives his next order.</summary>
    int GetLastDamage(ICombatParticipant participant);

    /// <summary>False while the player gives his orders</summary>
    bool IsRoundInProgress { get; }

    /// <summary>Whether there is enough room in front of the party to move forward</summary>
    bool CanAdvance { get; }
}
