using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

// Life points, spell points, conditions and skills. Those of the party belong to the game and are changed by events, a
// monster has its own sheet that ends with the battle.
public partial class Battle
{
    static TargetId Target(Combatant member) => new(AssetType.PartyMember, member.Participant.SheetId.Id);
    static int LifePoints(Combatant x) => x.Sheet?.Combat?.LifePoints?.Current ?? 0;
    static int SpellPoints(Combatant x) => x.Sheet?.Magic?.SpellPoints?.Current ?? 0;

    static PlayerConditions Conditions(Combatant x)
    {
        var conditions = x.Sheet?.Combat?.Conditions ?? 0;
        return CombatBuffs.IsFrozen(x.Participant) ? conditions | PlayerConditions.Paralysed : conditions;
    }

    static bool IsEndMonster(Combatant x) => !x.IsParty && ((x.Sheet?.UnknownE ?? 0) & 0x80) != 0;
    static int EffectiveSpeed(Combatant x) => (x.Sheet?.Attributes?.Speed?.Current ?? 0) + CombatBuffs.Bonus(x.Participant, CombatBuffs.BuffKind.Speed);
    static int StepsPerRound(Combatant x) => CombatGrid.Steps(x.Sheet?.Attributes?.Speed?.Current ?? 0);

    /// <summary>What a blow does without the strength. Somebody with bare hands and no claws can't hurt anybody.</summary>
    static int BaseDamage(Combatant x) => x.Sheet?.Combat == null
        ? 0
        : DamageCalculator.TotalAttack(x.Sheet.Combat) + CombatBuffs.Bonus(x.Participant, CombatBuffs.BuffKind.Attack);

    static int Skill(Combatant x, CombatBuffs.BuffKind kind)
    {
        var skills = x.Sheet?.Skills;
        int skill = (kind switch
        {
            CombatBuffs.BuffKind.CloseCombatSkill => skills?.CloseCombat?.Current,
            CombatBuffs.BuffKind.RangedCombatSkill => skills?.RangedCombat?.Current,
            CombatBuffs.BuffKind.CritSkill => skills?.CriticalChance?.Current,
            _ => null
        } ?? 0) + CombatBuffs.Bonus(x.Participant, kind);

        bool isWeaponSkill = kind != CombatBuffs.BuffKind.CritSkill;
        return DamageCalculator.EffectiveSkill(skill, isWeaponSkill, (Conditions(x) & PlayerConditions.Blind) != 0);
    }

    static void Change(Combatant monster, Action<CharacterSheet> change)
    {
        change(monster.Monster.Sheet);
        monster.Monster.Refresh();
    }

    // Playthrough Test Cockpit toggles: GodMode = party members take no damage; OneShotKill = monsters die in one hit.
    int ApplyDebugDamageOverride(Combatant victim, int amount)
        => victim.IsParty
            ? ReadVar(V.User.Debug.GodMode) ? 0 : amount
            : ReadVar(V.User.Debug.OneShotKill) ? Math.Max(amount, LifePoints(victim)) : amount;

    /// <summary>Take life points away without any fuss</summary>
    void LoseLife(Combatant victim, int amount)
    {
        var loss = (ushort)Math.Clamp(amount, 0, ushort.MaxValue);
        if (victim.IsParty)
            Raise(new DataChangeEvent(Target(victim), ChangeProperty.Health, NumericOperation.SubtractAmount, loss));
        else
        {
            Change(victim, x =>
            {
                x.Combat.LifePoints.Current = (ushort)Math.Max(0, x.Combat.LifePoints.Current - loss);
                if (x.Combat.LifePoints.Current == 0)
                    x.Combat.Conditions |= PlayerConditions.Unconscious;
            });
        }
    }

    readonly Queue<Combatant> _fallen = [];

    /// <summary>Hurt somebody. It wakes him up, and he may lose consciousness or die.</summary>
    void Damage(Combatant victim, int amount)
    {
        if (victim.IsGone)
            return;

        amount = ApplyDebugDamageOverride(victim, amount);
        if (amount <= 0)
            return;

        int tile = victim.Tile;
        ClearCondition(victim, PlayerCondition.Asleep);
        LoseLife(victim, amount);
        bool isDead = LifePoints(victim) == 0;

        Info($"[Combat] {victim.Participant.SheetId} takes {amount} damage (HP {LifePoints(victim)})");
        TraceLog.Emit("combat_damage", ("victim", victim.Participant.SheetId), ("tile", tile), ("damage", amount), ("hp", LifePoints(victim)));
        victim.LastDamage = amount;
        Raise(new CombatHitEvent(tile, amount, isDead, false, victim.Participant.SheetId));
        Say(Base.SystemText.CombatMsg_XReceivesNDamage, victim: victim, args: amount);

        if (!isDead)
            return;

        if (victim.IsParty)
            _fallen.Enqueue(victim);
        else
        {
            _experience += victim.Sheet.ExperienceReward;
            LeaveBehind(victim);
        }

        Leave(victim);
    }

    void Heal(Combatant patient, int amount)
    {
        if (amount <= 0)
            return;

        var gain = (ushort)Math.Min(ushort.MaxValue, amount);
        if (patient.IsParty)
            Raise(new DataChangeEvent(Target(patient), ChangeProperty.Health, NumericOperation.AddAmount, gain));
        else
        {
            Change(patient, x =>
            {
                var lp = x.Combat.LifePoints;
                lp.Current = (ushort)Math.Clamp(lp.Current + gain, lp.Current, Math.Max(lp.Current, lp.Max));
            });
        }

        Raise(new CombatHitEvent(patient.Tile, gain, false, true, patient.Participant.SheetId));
    }

    void ChangeSpellPoints(Combatant x, int delta)
    {
        if (x.IsParty)
        {
            var operation = delta > 0 ? NumericOperation.AddAmount : NumericOperation.SubtractAmount;
            Raise(new DataChangeEvent(Target(x), ChangeProperty.Mana, operation, (ushort)Math.Min(ushort.MaxValue, Math.Abs(delta))));
        }
        else
            Change(x, s => s.Magic.SpellPoints.Current = (ushort)Math.Clamp(s.Magic.SpellPoints.Current + delta, 0, s.Magic.SpellPoints.Max));
    }

    /// <summary>The conditions of the party are announced, a monster just has them.</summary>
    void SetCondition(Combatant x, PlayerCondition condition)
    {
        if ((Conditions(x) & condition.ToFlag()) != 0)
            return;

        if (x.IsParty)
        {
            Raise(new ChangeStatusEvent(Target(x), condition, NumericOperation.AddAmount, 1));
            Say((Base.SystemText)((int)Base.SystemText.Condition_XIsUnconscious + (int)condition), subject: x);
        }
        else
            Change(x, s => s.Combat.Conditions |= condition.ToFlag());
    }

    void ClearCondition(Combatant x, PlayerCondition condition)
    {
        if ((x.Sheet.Combat.Conditions & condition.ToFlag()) == 0)
            return;

        if (x.IsParty)
            Raise(new ChangeStatusEvent(Target(x), condition, NumericOperation.SubtractAmount, 1));
        else
            Change(x, s => s.Combat.Conditions &= ~condition.ToFlag());
    }

    /// <summary>These don't outlast the fight, whatever its result.</summary>
    void ClearCombatScopedConditions()
    {
        foreach (var member in _combatants.Where(x => x.IsParty))
        {
            ClearCondition(member, PlayerCondition.Irritated);
            ClearCondition(member, PlayerCondition.Asleep);
            ClearCondition(member, PlayerCondition.Panicking);
            ClearCondition(member, PlayerCondition.Fleeing);
            ClearCondition(member, PlayerCondition.Paralysed);
        }
    }

    /// <summary>Active-spell percent for party combatants (0 for monsters — the table is party-only).</summary>
    int ActiveSpell(Combatant x, int type)
        => x is { IsParty: true } ? TryResolve<IGameState>()?.GetActiveSpellPct(x.MemberId, type) ?? 0 : 0;

    /// <summary>Things in the mutable inventory of a monster, or an event for those of the party</summary>
    void UseUp(Combatant x, ItemSlotId hand)
    {
        if (x.IsParty)
            Raise(new Events.UseUpItemEvent(x.MemberId, hand));
        else
            Change(x, s => CombatEquipment.UseUp(s.Inventory, hand));
    }

    // Diagnostic kill-injection (see CombatDamageEvent): the same way as a strike
    void OnCombatDamage(CombatDamageEvent e)
    {
        if (_combatEnded || _roundInProgress)
            return;

        foreach (var victim in Present.Where(x => e.Tile < 0 ? !x.IsParty : x.Tile == e.Tile).ToList())
            Damage(victim, e.Amount);

        if (Present.Any())
            CheckBattleOver();
    }
}
