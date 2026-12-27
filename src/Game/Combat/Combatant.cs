using System.Collections.Generic;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

/// <summary>Somebody who takes part in a battle, with everything that is only of interest as long as it lasts.</summary>
sealed class Combatant(ICombatParticipant participant, bool isParty, int tile)
{
    public ICombatParticipant Participant { get; } = participant;
    public bool IsParty { get; } = isParty;

    /// <summary>-1 after having left the battle in one way or the other</summary>
    public int Tile { get; set; } = tile;
    public bool IsGone => Tile < 0;

    public CombatOrder Order { get; set; } = CombatOrder.None;

    /// <summary>What he lost in the last round, for the tactical map</summary>
    public int LastDamage { get; set; }

    /// <summary>In panic or mad. The player can't give orders.</summary>
    public bool IsOutOfControl { get; set; }

    /// <summary>The kinds of attack that a monster still tries</summary>
    public MonsterAi.AvailableActions Abilities { get; set; }

    /// <summary>The one that a monster is after, whatever happens around it</summary>
    public Combatant Quarry { get; set; }

    /// <summary>What magic does to him, and for how many more rounds</summary>
    public Dictionary<CombatEffect, int> Effects { get; } = [];
    public RageBonus Rage { get; set; } = RageBonus.None;

    public Monster Monster => Participant as Monster;
    public IEffectiveCharacterSheet Sheet => Participant.Effective;
    public PartyMemberId MemberId => new(Config.AssetType.PartyMember, Participant.SheetId.Id);
    public override string ToString() => $"{Participant.SheetId} at {Tile}: {Order.Action} {Order.Target}";
}

/// <summary>Something that hurts whoever stands on its square when the traps go off</summary>
/// <param name="Spell">The spell that put it there</param>
/// <param name="Strength">Strength of the spell in percent</param>
/// <param name="Damage">The damage at full strength</param>
/// <param name="Stays">The magic of lightning traps isn't used up</param>
public sealed record CombatTrap(SpellId Spell, int Strength, int Damage, bool Stays);
