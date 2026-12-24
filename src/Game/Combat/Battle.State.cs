using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Combat;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

// Life points, spell points and conditions
public partial class Battle
{
    /// <summary>
    /// Safely convert a combat participant's SheetId to a TargetId for events that flow
    /// through SheetApplier (ChangeStatusEvent, DataChangeEvent, etc.). TargetId only
    /// accepts PartyMember / NpcSheet / Target / None — passing a raw PartySheet or
    /// MonsterSheet throws ArgumentOutOfRangeException at construction time. For party
    /// members we map PartySheet.N → PartyMember.N (same numeric id, different enum
    /// namespace). For monsters there is no equivalent target — their state lives in
    /// Battle._liveHp + ICombatParticipant.Effective, so the caller should skip the
    /// event-raise instead.
    /// </summary>
    static TargetId? TryToTarget(ICombatParticipant p)
    {
        if (p?.SheetId == null) return null;
        var sheetId = p.SheetId;
        if (sheetId.Type == UAlbion.Config.AssetType.PartySheet)
            return new TargetId(UAlbion.Config.AssetType.PartyMember, sheetId.Id);
        // Monsters / other types: no compatible TargetId mapping.
        return null;
    }

    /// <summary>
    /// Apply non-melee damage (spells, traps) through the same HP-shadow + DataChangeEvent
    /// plumbing as melee hits, so deaths/unconsciousness resolve identically.
    /// </summary>
    // Playthrough Test Cockpit toggles: GodMode = party members take no damage; OneShotKill =
    // monsters die in one hit. Applied at both damage chokepoints (direct + melee). No-op unless
    // the debug var is set, so the combat hot path cost is a single bool read.
    int ApplyDebugDamageOverride(ICombatParticipant target, int amount)
    {
        if (target == null)
            return amount;

        if (target.SheetId.Type == AssetType.PartySheet)
            return ReadVar(V.User.Debug.GodMode) ? 0 : amount;

        return ReadVar(V.User.Debug.OneShotKill) ? Math.Max(amount, LifePoints(target)) : amount;
    }

    void ApplyDirectDamage(ICombatParticipant target, int amount)
    {
        if (target == null)
            return;
        amount = ApplyDebugDamageOverride(target, amount);
        if (amount <= 0)
            return;

        var clamped = (ushort)Math.Min(ushort.MaxValue, amount);
        var current = LifePoints(target);
        var next = Math.Max(0, current - clamped);
        _liveHp[target] = next;

        var targetId = TryToTarget(target);
        if (targetId != null)
            Raise(new DataChangeEvent(targetId.Value, ChangeProperty.Health, NumericOperation.SubtractAmount, clamped));

        Info($"[Combat] {target.SheetId} takes {clamped} damage (HP {next})");
        Raise(new CombatHitEvent(TileOf(target), clamped, next == 0, false));
        if (next == 0)
            RemoveMonsterCorpse(target);
    }

    void ApplyDirectHeal(ICombatParticipant target, int amount)
    {
        if (target == null || amount <= 0)
            return;

        var clamped = (ushort)Math.Min(ushort.MaxValue, amount);
        var max = target.Effective?.Combat?.LifePoints?.Max ?? int.MaxValue;
        var next = Math.Min(max, LifePoints(target) + clamped);
        _liveHp[target] = next;

        var targetId = TryToTarget(target);
        if (targetId != null)
            Raise(new DataChangeEvent(targetId.Value, ChangeProperty.Health, NumericOperation.AddAmount, clamped));

        Raise(new CombatHitEvent(TileOf(target), clamped, false, true));
    }

    /// <summary>
    /// Per-combatant turn gate — mirror of the original combat.c PerCombatantTurnGate
    /// (fcn.0004bf77 in MAIN.EXE). Asleep / Paralysed combatants skip their turn.
    /// Insane combatants still act but with random behaviour (which our auto-resolve
    /// already approximates with a deterministic melee swing).
    /// </summary>
    // Merged conditions: the Effective sheet (party + monster base) plus the monster shadow.
    UAlbion.Formats.Assets.Sheets.PlayerConditions Conditions(ICombatParticipant p)
    {
        var conds = p?.Effective?.Combat?.Conditions ?? UAlbion.Formats.Assets.Sheets.PlayerConditions.None;
        if (p != null && _liveConditions.TryGetValue(p, out var extra))
            conds |= extra;
        return conds;
    }

    // Apply a status condition to any combatant: party → persistent sheet via ChangeStatusEvent;
    // monster → the transient _liveConditions shadow. Returns true if newly applied.
    bool ApplyCondition(ICombatParticipant p, UAlbion.Formats.Assets.Sheets.PlayerCondition condition)
    {
        if (p == null) return false;
        var flag = UAlbion.Formats.Assets.Sheets.PlayerConditionExtensions.ToFlag(condition);
        if ((Conditions(p) & flag) != 0) return false; // already present

        var target = TryToTarget(p);
        if (target != null)
        {
            Raise(new ChangeStatusEvent(target.Value, condition, NumericOperation.AddAmount, 1));
        }
        else
        {
            _liveConditions.TryGetValue(p, out var cur);
            _liveConditions[p] = cur | flag;
        }
        return true;
    }

    bool CanAct(ICombatParticipant p)
    {
        var conds = Conditions(p);
        // UnconsciousMask = Unconscious | Poisoned | Asleep — none of these can act.
        if ((conds & UAlbion.Formats.Assets.Sheets.PlayerConditions.UnconsciousMask) != 0)
            return false;
        if ((conds & UAlbion.Formats.Assets.Sheets.PlayerConditions.Paralysed) != 0)
            return false;
        // Frost-line freeze (the original's kind-1 round-timed buff sets Paralysed and
        // clears it at expiry; we model it directly as a timed turn-skip).
        if (p != null && CombatBuffs.IsFrozen(p))
            return false;
        return true;
    }

    int LifePoints(ICombatParticipant p)
    {
        if (p == null) return 0;
        if (_liveHp.TryGetValue(p, out var hp))
            return hp;
        // Lazy seed from Effective on first read; subsequent damage updates the shadow.
        var initial = p.Effective?.Combat?.LifePoints?.Current ?? 0;
        _liveHp[p] = initial;
        return initial;
    }

    /// <summary>
    /// Add (+) or drain (−) SP on a combatant: party members via Mana events (persistent
    /// sheet), monsters via the battle SP shadow. Used by Steal Magic.
    /// </summary>
    void ModifySpellPoints(ICombatParticipant p, int delta)
    {
        if (p == null || delta == 0)
            return;

        if (p.SheetId.Type == AssetType.PartySheet)
        {
            var target = new TargetId(AssetType.PartyMember, p.SheetId.Id);
            var op = delta > 0 ? NumericOperation.AddAmount : NumericOperation.SubtractAmount;
            Raise(new DataChangeEvent(target, ChangeProperty.Mana, op, (ushort)Math.Min(ushort.MaxValue, Math.Abs(delta))));
        }
        else
        {
            int max = p.Effective?.Magic?.SpellPoints?.Max ?? int.MaxValue;
            _liveSp[p] = Math.Clamp(SpellPoints(p) + delta, 0, max);
        }
    }

    /// <summary>
    /// Current SP: party members read their live sheet (Mana events keep it current);
    /// monsters use the battle-scoped shadow so casts actually drain their pool.
    /// </summary>
    int SpellPoints(ICombatParticipant p)
    {
        if (p == null) return 0;
        if (p.SheetId.Type == AssetType.PartySheet)
            return p.Effective?.Magic?.SpellPoints?.Current ?? 0;
        if (_liveSp.TryGetValue(p, out var sp))
            return sp;
        var initial = p.Effective?.Magic?.SpellPoints?.Current ?? 0;
        _liveSp[p] = initial;
        return initial;
    }
}
