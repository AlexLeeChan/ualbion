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

// Spells and magic items
public partial class Battle
{
    /// <summary>
    /// Monster AI magic commit: cast the first affordable known spell at the nearest live
    /// enemy. Returns false (clearing the Magic bit for this turn) when nothing is castable.
    /// SP comes from the battle shadow, so repeated casts drain the monster's pool.
    /// </summary>
    bool TryMonsterCast(ICombatParticipant caster)
    {
        var spells = caster?.Effective?.Magic?.KnownSpells;
        if (spells == null || spells.Count == 0)
            return false;

        // Candidate filter (RE 5B §4.2, fcn.0004fd56): known + affordable + combat
        // environment + OFFENSIVE targets only (0x38 — monsters never self-buff);
        // the pick is UNIFORM RANDOM over the candidates (fcn.00050360).
        int sp = SpellPoints(caster);
        var candidates = new List<SpellId>();
        foreach (var spellId in spells)
        {
            var spell = Assets.LoadSpell(spellId);
            if (spell == null || spell.Cost <= 0 || spell.Cost > sp)
                continue;
            if ((spell.Environments & UAlbion.Formats.Assets.SpellEnvironments.Combat) == 0)
                continue;
            const UAlbion.Formats.Assets.SpellTargets offensive =
                UAlbion.Formats.Assets.SpellTargets.OneMonster
                | UAlbion.Formats.Assets.SpellTargets.RowOfMonsters
                | UAlbion.Formats.Assets.SpellTargets.AllMonsters;
            if ((spell.Targets & offensive) == 0)
                continue;
            candidates.Add(spellId);
        }

        if (candidates.Count == 0)
            return false;

        var target = LiveParticipants(forParty: !IsParty(caster)).FirstOrDefault();
        if (target == null)
            return false;

        var rng = Resolve<IRandom>();
        CastQueuedSpell(caster, candidates[rng.Generate(candidates.Count)], TileOf(target));
        return true;
    }

    /// <summary>
    /// Resolve a queued spell cast through the SpellEffectRegistry: consume SP, apply the
    /// effect to the occupant of the target tile (or the caster for self-target picks).
    /// </summary>
    void CastQueuedSpell(ICombatParticipant caster, SpellId spellId, int targetTile)
    {
        if (caster == null || spellId.IsNone)
            return;

        var spell = Assets.LoadSpell(spellId);
        int cost = spell?.Cost ?? 0;
        int sp = SpellPoints(caster);
        // Over-cast (RE'd fcn.0006042c, docs/re/RE_FIDELITY1.md): a caster short on SP does NOT refuse — it
        // pays the SP shortfall in Stamina-scaled LIFE POINTS (all SP is spent, then LP). Higher
        // Stamina is cheaper (Stamina 100 = ½ LP per missing SP; Stamina 0 = 2 LP). Refuse ONLY when
        // even the caster's LP can't cover it (the cast would kill them). The LP is charged alongside
        // SP in the not-Failed block below.
        int lpSurcharge = 0;
        if (cost > 0 && sp < cost)
        {
            int stamina = caster.Effective?.Attributes?.Stamina?.Current ?? 0;
            int staminaFactor = Math.Max(1, (100 - stamina) * 3 / 2 + 50);
            lpSurcharge = (cost - sp) * staminaFactor / 100;
            if (lpSurcharge > LifePoints(caster))
            {
                Info($"[Combat] {caster.SheetId} can't afford {spellId} even in LP ({sp}/{cost} SP, surcharge {lpSurcharge} > LP {LifePoints(caster)})");
                return;
            }
        }

        // RE'd mastery multiplier M = max(1, (mastery+50)/100); mastery is the per-spell
        // 0..10000 value grown by MagicTalent on each cast (docs/re/RE_COMBAT.md "Punch-list RE").
        ushort mastery = 0;
        caster.Effective?.Magic?.SpellStrengths?.TryGetValue(spellId, out mastery);
        int m = Math.Max(1, (mastery + 50) / 100);

        var rng = Resolve<IRandom>();

        var recipients = EnumerateSpellRecipients(caster, spellId, spell, targetTile, out bool selfManagedArea);

        if (recipients.Count == 0 && !selfManagedArea)
        {
            // Nothing in the area: fizzle (SYSTEXTS 698 "the spell does not hit anybody" — a
            // message, not a sample; fcn.0005fb21 @0x5fd08) and the action is not consumed —
            // RE 5B: zero continuations leave the combatant's action slot intact.
            ShowCombatMessage(Base.SystemText.Magic_XSpellDoesNotHitAnybody, caster);
            Info($"[Combat] {caster.SheetId} casts {spellId} but nothing is in the area (fizzle)");
            return;
        }

        SpellCastContext BuildContext(ICombatParticipant target) => new()
        {
            Caster = caster,
            Target = target,
            CombatTargetPosition = targetTile,
            SpellStrength = (byte)(caster.Effective?.Level ?? 1),
            MasteryMultiplier = m,
            Random = max => rng.Generate(max),
            RaiseEvent = Raise,
            ApplyDamage = ApplyDirectDamage,
            ApplyHeal = ApplyDirectHeal,
            PlaceTrap = (tile, damage) => _traps[tile] = damage,
            RemoveTrap = tile => _traps.Remove(tile),
            GetLiveEnemies = () => EnumerateTilesRowMajor(enemyOf: caster).ToList(),
            GetAllies = () => LiveParticipants(forParty: IsParty(caster)).ToList(),
            HoursAwake = () => TryResolve<IGameState>()?.HoursSinceResting ?? 0,
            ModifySp = ModifySpellPoints,
            GetActiveSpellPct = LookupActiveSpellPct,
            // Instant kill = LP wipe through the normal damage path so death / corpse /
            // XP-pool handling resolve identically (the original's fcn.0004e247).
            InstantKill = p => ApplyDirectDamage(p, Math.Max(1, LifePoints(p))),
            SoulRise = p => Raise(new CombatSoulRiseEvent(TileOf(p))), // banish dissolve VFX
            ApplyCondition = (p, c) => ApplyCondition(p, c), // status debuffs land on monsters too
            GetConditions = Conditions // includes the transient monster-condition shadow
        };

        // Cast VISUAL (RE docs/re/RE_SPELLANIM.md): orb / projectile / impact over the recipient tiles.
        RaiseSpellCastVisual(caster, spellId, recipients);

        var outcome = SpellCastOutcome.Failed;
        if (selfManagedArea || recipients.Count == 0)
        {
            outcome = SpellEffectRegistry.Cast(spellId, BuildContext(recipients.FirstOrDefault() ?? caster));
        }
        else
        {
            foreach (var recipient in recipients)
            {
                var result = SpellEffectRegistry.Cast(spellId, BuildContext(recipient));
                // CMB-02: precedence Hit > Resisted > Failed. A real attempt (Hit/Resisted) on any
                // recipient must never be downgraded to Failed by a later no-op recipient, else the
                // whole area cast refunds SP. Outcome stays Failed only when EVERY recipient failed.
                if (result == SpellCastOutcome.Hit || (result == SpellCastOutcome.Resisted && outcome != SpellCastOutcome.Hit))
                    outcome = result;
                if (Exchange == null || _combatEnded)
                    return; // an area kill may have ended the battle mid-loop
            }
        }

        Info($"[Combat] {caster.SheetId} casts {spellId} at tile {targetTile} ({recipients.Count} target(s)): {outcome}");
        TraceLog.Emit("combat_cast", ("actor", caster.SheetId), ("spell", spellId), ("tile", targetTile), ("targets", recipients.Count), ("outcome", outcome));

        // CMB-02: a Failed outcome is a documented no-op (heal at full HP, cure of an absent
        // status, re-inflict of an existing debuff) — it must charge no SP and grow no mastery,
        // matching the field-menu path (PartyMagicMenu returns early on Failed). Resisted is a
        // real attempt and still consumes SP per the original.
        if (outcome != SpellCastOutcome.Failed)
        {
            Raise(new CombatCastEvent(spellId)); // cast SFX (CombatAudio)

            // SP is consumed when the cast is attempted, regardless of resist.
            if (cost > 0)
            {
                var casterTarget = TryToTarget(caster);
                if (casterTarget != null)
                    Raise(new DataChangeEvent(casterTarget.Value, ChangeProperty.Mana, NumericOperation.SubtractAmount, (ushort)cost));
                else
                    _liveSp[caster] = Math.Max(0, SpellPoints(caster) - cost); // monster SP shadow

                // Over-cast surcharge: pay the SP shortfall in LP (computed at the cost check). SP is
                // already floored at 0 by the SubtractAmount/Max(0,..) above.
                if (lpSurcharge > 0)
                    ApplyDirectDamage(caster, lpSurcharge);
            }

            // Mastery improves with use (RE post-cast fcn.000603ae: mastery += MagicTalent, cap
            // 10000). Persisted on the caster's base sheet — party casters only; GetSheet returns
            // null for transient monster clones, so their mastery stays fixed.
            GrowSpellMastery(caster, spellId);
        }
    }

    void GrowSpellMastery(ICombatParticipant caster, SpellId spellId)
    {
        if (caster == null)
            return;
        var sheet = TryResolve<IGameState>()?.GetSheet(caster.SheetId);
        var strengths = sheet?.Magic?.SpellStrengths;
        if (strengths == null)
            return;
        int talent = sheet.Attributes?.MagicTalent?.Current ?? 0;
        if (talent <= 0)
            return;
        strengths.TryGetValue(spellId, out var current);
        strengths[spellId] = CombatFormulas.GrowMastery(current, talent);

        // The effective sheet holds a DeepClone of Magic and only refreshes on
        // InventoryChangedEvent (PartyMember.InventoryChanged → UpdateSheet; SheetChangedEvent
        // has no subscribers). Without this the next cast reads the STALE mastery — M stuck at
        // its battle-start value no matter how much the caster practises.
        Raise(new UAlbion.Game.Events.Inventory.InventoryChangedEvent(
            new UAlbion.Formats.Assets.Inv.InventoryId(sheet.Id)));
    }

    /// <summary>
    /// Target-AREA enumeration (RE 5B fcn.0005ef24/fcn.0005fb21): RowOfMonsters hits
    /// every enemy in the picked tile's 6-tile grid row; AllMonsters hits every
    /// living enemy; DeadParty (0x04) is actually the WHOLE LIVING PARTY; the rest
    /// are single-target. Each recipient runs the effect (and its own gate)
    /// separately. GoddessWrath manages its own victims (the random picker).
    /// Shared by spellbook casts and magic-item uses — the original's cast core is the
    /// same code path for both (RE 5B fcn.0005fdf7; only the mastery multiplier differs).
    /// </summary>
    // Fire the cast-visual event for the recipient tiles (skipped when there are none, e.g.
    // pure self-buffs, which have no CombatSpellFx entry anyway).
    void RaiseSpellCastVisual(ICombatParticipant caster, SpellId spellId, List<ICombatParticipant> recipients)
    {
        if (recipients == null || recipients.Count == 0)
            return;
        var targetTiles = new List<int>(recipients.Count);
        foreach (var r in recipients)
        {
            int t = TileOf(r);
            if (t >= 0) targetTiles.Add(t);
        }
        if (targetTiles.Count > 0)
            Raise(new CombatSpellCastEvent(spellId, TileOf(caster), targetTiles));
    }

    List<ICombatParticipant> EnumerateSpellRecipients(
        ICombatParticipant caster, SpellId spellId, UAlbion.Formats.Assets.SpellData spell,
        int targetTile, out bool selfManagedArea)
    {
        var targets = spell?.Targets ?? default;
        selfManagedArea = SpellEffectRegistry.TryGet(spellId, out var registered)
                          && registered is Spells.GoddessWrathEffect;

        var recipients = new List<ICombatParticipant>();
        switch (SpellTargeting.Classify(targets, selfManagedArea))
        {
            case SpellArea.AllMonsters:
                recipients.AddRange(EnumerateTilesRowMajor(enemyOf: caster));
                break;

            case SpellArea.Row:
            {
                int row = targetTile >= 0
                    ? targetTile / SavedGame.CombatColumns
                    : TileOf(LiveParticipants(forParty: !IsParty(caster)).FirstOrDefault());
                if (row >= 0)
                    foreach (var p in EnumerateTilesRowMajor(enemyOf: caster))
                        if (TileOf(p) / SavedGame.CombatColumns == row)
                            recipients.Add(p);
                break;
            }

            case SpellArea.WholeParty:
                // 0x04 = whole living party (the "DeadParty" name predates the RE).
                recipients.AddRange(LiveParticipants(forParty: IsParty(caster)));
                break;

            default: // SpellArea.SingleTarget
            {
                var single = targetTile >= 0 && targetTile < _tiles.Length ? _tiles[targetTile] : null;
                if (single == null || LifePoints(single) <= 0)
                {
                    // Empty / dead tile picked: monster-targeting spells retarget the
                    // nearest live enemy (like melee); party-targeting ones self-cast.
                    single = SpellTargeting.IsOffensive(targets)
                        ? LiveParticipants(forParty: !IsParty(caster)).FirstOrDefault() ?? caster
                        : caster;
                }
                recipients.Add(single);
                break;
            }
        }

        return recipients;
    }

    /// <summary>
    /// Resolve a queued magic-item use: cast the item's spell with no SP cost; a charge
    /// (or one consumable) is consumed on success via ConsumeItemChargeEvent below.
    /// </summary>
    void UseQueuedItem(ICombatParticipant user, QueueCombatActionEvent pending)
    {
        // The combat UI resolves the item's spell before queueing; a harness/script queue
        // may pass only the item — resolve its spell here so both paths behave the same.
        if (pending.Spell.IsNone && !pending.Item.IsNone)
        {
            var itemSpell = Assets.LoadItem(pending.Item)?.Spell ?? default;
            if (!itemSpell.IsNone)
                pending = pending with { Spell = itemSpell };
        }

        if (user == null || pending.Spell.IsNone)
            return;

        // CMB-03 (area half): item casts run the same target-area enumeration as spellbook
        // casts — the original's cast core is shared, so an area item-spell (e.g. a wand
        // firing Frost Avalanche) hits its whole row/side rather than a single tile.
        var spell = Assets.LoadSpell(pending.Spell);
        var recipients = EnumerateSpellRecipients(user, pending.Spell, spell, pending.TargetTile, out bool selfManagedArea);
        if (recipients.Count == 0 && !selfManagedArea)
        {
            // Nothing in the area: fizzle (SYSTEXTS 698 — a message, not a sample); no charge
            // is consumed — matches the spell path's zero-continuation rule (RE 5B).
            ShowCombatMessage(Base.SystemText.Magic_XSpellDoesNotHitAnybody, user);
            Info($"[Combat] {user.SheetId} uses item {pending.Item} ({pending.Spell}) but nothing is in the area (fizzle)");
            return;
        }

        var rng = Resolve<IRandom>();
        SpellCastContext BuildContext(ICombatParticipant target) => new()
        {
            Caster = user,
            Target = target,
            CombatTargetPosition = pending.TargetTile,
            SpellStrength = 1,
            // Item casts run at the FLAT multiplier 50 (RE 5B: cast core fcn.0005fdf7
            // @0x5fe34 returns 0x32 for any item slot) — no SP cost, no mastery growth.
            MasteryMultiplier = 50,
            Random = max => rng.Generate(max),
            RaiseEvent = Raise,
            ApplyDamage = ApplyDirectDamage,
            ApplyHeal = ApplyDirectHeal,
            PlaceTrap = (tile, damage) => _traps[tile] = damage,
            RemoveTrap = tile => _traps.Remove(tile),
            GetLiveEnemies = () => EnumerateTilesRowMajor(enemyOf: user).ToList(),
            GetAllies = () => LiveParticipants(forParty: IsParty(user)).ToList(),
            HoursAwake = () => TryResolve<IGameState>()?.HoursSinceResting ?? 0,
            ModifySp = ModifySpellPoints,
            GetActiveSpellPct = LookupActiveSpellPct,
            InstantKill = p => ApplyDirectDamage(p, Math.Max(1, LifePoints(p))),
            SoulRise = p => Raise(new CombatSoulRiseEvent(TileOf(p))),
            // CMB-03: item casts need the same condition hooks as spellbook casts, otherwise
            // InflictStatusEffect falls back to the PartySheet-only event path and silently
            // no-ops against monsters.
            ApplyCondition = (p, c) => ApplyCondition(p, c),
            GetConditions = Conditions
        };

        RaiseSpellCastVisual(user, pending.Spell, recipients);

        var outcome = SpellCastOutcome.Failed;
        if (selfManagedArea)
        {
            outcome = SpellEffectRegistry.Cast(pending.Spell, BuildContext(recipients.FirstOrDefault() ?? user));
        }
        else
        {
            foreach (var recipient in recipients)
            {
                var result = SpellEffectRegistry.Cast(pending.Spell, BuildContext(recipient));
                // Same outcome precedence as spellbook casts (CMB-02): Hit > Resisted > Failed,
                // so one no-op recipient can't turn a landed area cast into a free one.
                if (result == SpellCastOutcome.Hit || (result == SpellCastOutcome.Resisted && outcome != SpellCastOutcome.Hit))
                    outcome = result;
                if (Exchange == null || _combatEnded)
                    return; // an area kill may have ended the battle mid-loop
            }
        }

        Info($"[Combat] {user.SheetId} uses item {pending.Item} ({pending.Spell}) at tile {pending.TargetTile} ({recipients.Count} target(s)): {outcome}");
        TraceLog.Emit("combat_use_item", ("actor", user.SheetId), ("item", pending.Item), ("spell", pending.Spell), ("targets", recipients.Count), ("outcome", outcome));

        if (outcome != SpellCastOutcome.Failed)
        {
            Raise(new CombatCastEvent(pending.Spell)); // cast SFX (CombatAudio)

            // Consume a charge from the item that was used (party members only —
            // monster items aren't tracked in inventories).
            if (user.SheetId.Type == AssetType.PartySheet && !pending.Item.IsNone)
                Raise(new ConsumeItemChargeEvent(new PartyMemberId(AssetType.PartyMember, user.SheetId.Id), pending.Item));
        }
    }
}
