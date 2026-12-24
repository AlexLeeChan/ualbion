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

// What a combatant does in its turn, except for magic
public partial class Battle
{
    /// <summary>
    /// Take a single combatant's turn — AP-loop attack pattern reverse-engineered from
    /// MAIN.EXE fcn.0004ef8b (school-6 spell resolver). The original engine spends each
    /// AP point as one attack/cast attempt, stopping once the attempt lands.
    /// </summary>
    void TakeTurn(ICombatParticipant attacker, bool forParty)
    {
        // Monster turns: weighted-random action pick, RE'd from MAIN.EXE (docs/re/RE_COMBAT.md
        // "Punch-list RE" item 4). Setup grants every monster Melee|Ranged and adds Magic
        // when the sheet has spells; Magic is disabled at 0 SP. The 16-entry weight table
        // favours Magic/Ranged 6/16 each over Melee 4/16; failed commits clear their bit.
        // Honour the per-combatant status gate FIRST (fcn.0004bf77): Asleep skips the
        // turn; Panicking is auto-piloted into flight toward its own back edge (party
        // members too — flag+4 bit2 puts them under AI control); Insane acts randomly.
        var conds = Conditions(attacker);
        var outcome = MonsterAi.ResolveStatusBehavior(conds);
        if (outcome == MonsterAi.StatusOutcome.SkipTurn)
            return;
        if (outcome == MonsterAi.StatusOutcome.Flee) // Panicking
        {
            PanicFlee(attacker);
            return;
        }
        if (outcome == MonsterAi.StatusOutcome.InsaneRandomAct)
        {
            InsaneTurn(attacker);
            return;
        }

        if (!forParty)
        {
            // Monster voluntary flight (fcn.0004fb63): the behaviour-table fight
            // predicate runs before any action choice; a broken monster takes the same
            // flee path as panic. Class-bit 0x80 creatures never flee.
            if (MoraleBroken(attacker))
            {
                PanicFlee(attacker);
                return;
            }

            var available = MonsterAi.AvailableActions.Melee | MonsterAi.AvailableActions.Ranged;
            int sp = SpellPoints(attacker);
            if (sp > 0 && (attacker?.Effective?.Magic?.KnownSpells?.Count ?? 0) > 0)
                available |= MonsterAi.AvailableActions.Magic;

            var aiRng = Resolve<IRandom>();
            var picked = MonsterAi.ChooseNormalAction(available, () => aiRng.Generate(16), bit => bit switch
            {
                MonsterAi.AvailableActions.Magic => TryMonsterCast(attacker),
                MonsterAi.AvailableActions.Melee => true, // resolved by the strike loop below
                // Ranged commits when the mob holds a usable long-range weapon (typeid 6
                // + ammo per fcn.000513bf); the strike pipeline rolls LongRangeCombat.
                MonsterAi.AvailableActions.Ranged => RangedUsable(attacker),
                _ => false,
            });

            if (picked == MonsterAi.AvailableActions.Magic)
                return; // the cast already resolved this turn
        }

        // Pull the player's queued choice (if any). Defaults to Melee for unset members
        // and for all monsters — matches the original engine's behaviour where unconfigured
        // combatants fall back to attack-nearest.
        var pending = forParty ? ConsumePendingAction(attacker) : DefaultAction;
        var chosenAction = pending.Action;
        var chosenTile = pending.TargetTile;

        // Skip-turn actions (DoNothing) exit early.
        if (chosenAction == CombatAction.None)
            return;

        if (chosenAction == CombatAction.Retreat)
        {
            ExecuteRetreat(attacker);
            return;
        }

        if (chosenAction == CombatAction.Move)
        {
            MoveCombatant(attacker, chosenTile);
            return;
        }

        if (chosenAction is CombatAction.CastSpell or CombatAction.CastSchool5 or CombatAction.CastSchool6)
        {
            // Cancel mask 0xF31 (vtable_1 kind 5): Irritated blocks casting at execution.
            if ((conds & UAlbion.Formats.Assets.Sheets.PlayerConditions.Irritated) != 0)
            {
                Info($"[Combat] {attacker.SheetId}'s cast is cancelled (Irritated)");
                return;
            }
            CastQueuedSpell(attacker, pending.Spell, chosenTile);
            return;
        }

        if (chosenAction == CombatAction.UseItem)
        {
            UseQueuedItem(attacker, pending);
            return;
        }

        ResolveAttackAction(attacker, forParty, chosenTile);
    }

    /// <summary>
    /// The attack action (melee/ranged), per the RE'd planners+executors (RE 5A):
    /// a usable long-range weapon FORCES ranged (whole grid, no LoS); otherwise melee is
    /// restricted to the 8 Chebyshev-adjacent tiles at planning time — when no enemy is
    /// adjacent the AI converts the attack into a greedy approach move. The combatant
    /// strikes ActionPoints (sheet+0x11) times (×2 under Hurry); the strike loop stops
    /// when the target dies (snd 453 in the original), the ammo reserve empties (454) or
    /// the weapon breaks — NOT on a successful hit.
    /// </summary>
    void ResolveAttackAction(ICombatParticipant attacker, bool forParty, int chosenTile)
    {
        bool ranged = RangedUsable(attacker);
        ICombatParticipant target = null;

        if (chosenTile >= 0 && chosenTile < _tiles.Length)
        {
            target = _tiles[chosenTile];
            if (target == null || LifePoints(target) <= 0)
                target = null;
        }

        if (!ranged)
        {
            // Melee reach: the target must be Chebyshev-adjacent (fcn.0004d512).
            if (target != null && !IsAdjacent(attacker, target))
                target = null;
            target ??= AdjacentEnemy(attacker);

            if (target == null)
            {
                // No adjacent enemy: the attack intent converts to a greedy approach
                // move toward the nearest enemy's column (fcn.00050887).
                ApproachMove(attacker);
                return;
            }
        }
        else
        {
            target ??= LiveParticipants(forParty: !forParty).FirstOrDefault();
            if (target == null)
                return;
        }

        int strikes = attacker?.Effective?.Combat?.ActionPoints ?? 1;
        if (strikes < 1) strikes = 1;
        // Hurry doubles the strike count — the original's "powered" flag at
        // Combatant+0x04 bit 0 (fcn.0004ef8b / the attack planners).
        if (CombatBuffs.IsBerserk(attacker))
            strikes <<= 1;

        int ammoReserve = ranged ? CountAmmo(attacker) : int.MaxValue;
        for (int strike = 0; strike < strikes; strike++)
        {
            if (LifePoints(target) <= 0)
                return; // target tile empty mid-action — remaining strikes are lost (snd 453)

            if (ranged && ammoReserve != int.MaxValue)
            {
                if (ammoReserve <= 0)
                {
                    // Reserve exhausted: SYSTEXTS 454 + no further strikes (fcn.0004f4da @0x4f5a9 —
                    // a message, not a sample; docs/re/RE_COMBATAUDIO.md).
                    ShowCombatMessage(Base.SystemText.CombatMsg_XHasUsedUpHisAmmunition, attacker);
                    return;
                }
                ConsumeAmmo(attacker); // consumed BEFORE the to-hit roll — misses burn ammo
                ammoReserve--;
            }

            ApplyMeleeAttack(attacker, target);
            if (Exchange == null || _combatEnded)
                return;
        }
    }

    bool IsAdjacent(ICombatParticipant a, ICombatParticipant b)
    {
        // Adjacency must use the live battle GRID: combat moves update _tiles only —
        // CombatPosition stays frozen at the initial placement, so using it here rejected
        // (or wrongly accepted) melee targets as soon as either side had moved.
        if (a == null || b == null) return false;
        int ta = TileOf(a), tb = TileOf(b);
        if (ta < 0 || tb < 0) return false;
        int dx = Math.Abs(ta % SavedGame.CombatColumns - tb % SavedGame.CombatColumns);
        int dy = Math.Abs(ta / SavedGame.CombatColumns - tb / SavedGame.CombatColumns);
        return Math.Max(dx, dy) == 1 || (dx == 0 && dy == 0);
    }

    ICombatParticipant AdjacentEnemy(ICombatParticipant attacker)
    {
        int tile = TileOf(attacker);
        if (tile < 0) return null;
        int col = tile % SavedGame.CombatColumns, row = tile / SavedGame.CombatColumns;
        bool attackerIsParty = IsParty(attacker);
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int nc = col + dx, nr = row + dy;
                if (nc < 0 || nr < 0 || nc >= SavedGame.CombatColumns || nr >= SavedGame.CombatRows) continue;
                var p = _tiles[nr * SavedGame.CombatColumns + nc];
                if (p != null && LifePoints(p) > 0 && IsParty(p) != attackerIsParty)
                    return p;
            }
        }
        return null;
    }

    /// <summary>
    /// Greedy approach move toward the nearest enemy's column (fcn.00050887): per step —
    /// straight at the enemy rows, else diagonal, else sideways toward the target column
    /// (50/50 random order), else stop. Up to clamp(Speed/30, 1, 3) steps; a blocked
    /// funnel truncates the move (no backtracking).
    /// </summary>
    void ApproachMove(ICombatParticipant mover)
    {
        int tile = TileOf(mover);
        if (tile < 0) return;
        var enemy = LiveParticipants(forParty: !IsParty(mover)).FirstOrDefault();
        int targetCol = enemy != null ? TileOf(enemy) % SavedGame.CombatColumns : -1;
        GreedyStep(mover, towardRow: IsParty(mover) ? -1 : +1, targetCol);
    }

    /// <summary>
    /// Forced flight toward the combatant's own back edge (fcn.0004bff7 party →
    /// row 4 / fcn.00050c15 monster → row 0); when already AT the edge, Retreat fires
    /// (leaving the battle this round).
    /// </summary>
    void PanicFlee(ICombatParticipant p)
    {
        int tile = TileOf(p);
        if (tile < 0) return;
        int edgeRow = IsParty(p) ? SavedGame.CombatRows - 1 : 0;
        if (tile / SavedGame.CombatColumns == edgeRow)
        {
            ExecuteRetreat(p);
            return;
        }

        GreedyStep(p, towardRow: IsParty(p) ? +1 : -1, targetCol: -1);
    }

    /// <summary>
    /// The shared greedy stepper: straight in the row direction, else diagonal, else
    /// sideways (toward targetCol when given, else 50/50 random first side), up to
    /// clamp(Speed/30, 1, 3) steps. Commits the final tile through MoveCombatantDirect.
    /// </summary>
    void GreedyStep(ICombatParticipant mover, int towardRow, int targetCol)
    {
        int tile = TileOf(mover);
        if (tile < 0) return;
        int col = tile % SavedGame.CombatColumns, row = tile / SavedGame.CombatColumns;
        int steps = Math.Clamp((mover.Effective?.Attributes?.Speed?.Current ?? 0) / 30, 1, 3);
        var rng = Resolve<IRandom>();

        bool Free(int c, int r)
        {
            if (c < 0 || r < 0 || c >= SavedGame.CombatColumns || r >= SavedGame.CombatRows)
                return false;
            bool rowAllowed = IsParty(mover) ? r >= SavedGame.CombatRowsForMobs : r <= SavedGame.CombatRowsForMobs;
            if (!rowAllowed) return false;
            var occupant = _tiles[r * SavedGame.CombatColumns + c];
            return occupant == null || LifePoints(occupant) <= 0;
        }

        var waypoints = new List<int>();
        for (int s = 0; s < steps; s++)
        {
            int nr = row + towardRow;
            int sideFirst = targetCol >= 0
                ? Math.Sign(targetCol - col) is int sign && sign != 0 ? sign : (rng.Generate(2) == 0 ? -1 : 1)
                : (rng.Generate(2) == 0 ? -1 : 1);

            if (nr >= 0 && nr < SavedGame.CombatRows && Free(col, nr)) { row = nr; }
            else if (nr >= 0 && nr < SavedGame.CombatRows && Free(col + sideFirst, nr)) { col += sideFirst; row = nr; }
            else if (nr >= 0 && nr < SavedGame.CombatRows && Free(col - sideFirst, nr)) { col -= sideFirst; row = nr; }
            else if (targetCol >= 0 && col != targetCol && Free(col + sideFirst, row)) { col += sideFirst; }
            else break; // stuck — partial path kept
            waypoints.Add(row * SavedGame.CombatColumns + col);
        }

        int dest = row * SavedGame.CombatColumns + col;
        if (dest != tile)
            MoveCombatantDirect(mover, tile, dest, waypoints);
    }

    /// <summary>Commit a validated move (grid swap + message + trap trigger) without range checks.</summary>
    void MoveCombatantDirect(ICombatParticipant mover, int fromTile, int toTile, IReadOnlyList<int> waypoints = null)
    {
        _tiles[fromTile] = null;
        _tiles[toTile] = mover;
        ShowCombatMessage(Base.SystemText.CombatMsg_XIsMoving, mover); // SYSTEXTS 444
        Info($"[Combat] {mover.SheetId} moves from tile {fromTile} to {toTile}");
        TraceLog.Emit("combat_move", ("actor", mover.SheetId), ("from", fromTile), ("to", toTile));
        Raise(new CombatWalkEvent(fromTile, waypoints ?? [toTile])); // view lerps along the path

        if (_traps.TryGetValue(toTile, out var trapDamage))
        {
            _traps.Remove(toTile);
            Info($"[Combat] {mover.SheetId} triggers a trap on tile {toTile} for {trapDamage} damage");
            ApplyDirectDamage(mover, trapDamage);
        }
    }

    /// <summary>
    /// The Retreat executor (fcn.0004f5d3): edge-row only (party row 4 / monster row 0);
    /// sets Fleeing and REMOVES the combatant from the battle the same round. A fleeing
    /// monster still credits its XP reward to the pool (fcn.0004b49e path).
    /// </summary>
    void ExecuteRetreat(ICombatParticipant p)
    {
        int tile = TileOf(p);
        if (tile < 0) return;
        int edgeRow = IsParty(p) ? SavedGame.CombatRows - 1 : 0;
        if (tile / SavedGame.CombatColumns != edgeRow)
            return; // not at the edge yet — no-op

        ShowCombatMessage(Base.SystemText.CombatMsg_XIsFleeing, p); // SYSTEXTS 445
        _tiles[tile] = null;
        _removed.Add(p);

        if (IsParty(p))
        {
            _fledParty = true;
            var targetId = TryToTarget(p);
            if (targetId != null)
                Raise(new ChangeStatusEvent(targetId.Value, UAlbion.Formats.Assets.Sheets.PlayerCondition.Fleeing, NumericOperation.AddAmount, 1));
        }
        else
        {
            // A fled monster still pays XP (RE 5A: the Retreat executor adds sheet+0x20).
            _xpPool += p.Effective?.ExperienceReward ?? 0;
        }

        Info($"[Combat] {p.SheetId} fled the battle");
        TraceLog.Emit("combat_fled", ("actor", p.SheetId));
    }

    /// <summary>
    /// Insane turn (fcn.0004c1e4): exact 50/50 (rand%8 >= 4) random-move-first vs
    /// attack-first with the other as fallback. The attack target is UNIFORM over all
    /// occupied tiles of BOTH sides (the original spoofs the combatant's kind), ranged
    /// preferred when usable; melee picks among adjacent occupants of either side.
    /// </summary>
    void InsaneTurn(ICombatParticipant p)
    {
        var rng = Resolve<IRandom>();
        bool moveFirst = rng.Generate(8) >= 4;
        if (moveFirst && TryInsaneMove(p, rng)) return;
        if (TryInsaneAttack(p, rng)) return;
        if (!moveFirst) TryInsaneMove(p, rng);
    }

    bool TryInsaneMove(ICombatParticipant p, IRandom rng)
    {
        int tile = TileOf(p);
        if (tile < 0) return false;
        int col = tile % SavedGame.CombatColumns, row = tile / SavedGame.CombatColumns;
        int range = Math.Clamp((p.Effective?.Attributes?.Speed?.Current ?? 0) / 30, 1, 3);

        var candidates = new List<int>();
        for (int r = Math.Max(0, row - range); r <= Math.Min(SavedGame.CombatRows - 1, row + range); r++)
        {
            bool rowAllowed = IsParty(p) ? r >= SavedGame.CombatRowsForMobs : r <= SavedGame.CombatRowsForMobs;
            if (!rowAllowed) continue;
            for (int c = Math.Max(0, col - range); c <= Math.Min(SavedGame.CombatColumns - 1, col + range); c++)
            {
                int t = r * SavedGame.CombatColumns + c;
                if (t == tile) continue;
                var occupant = _tiles[t];
                if (occupant == null || LifePoints(occupant) <= 0)
                    candidates.Add(t);
            }
        }

        if (candidates.Count == 0)
            return false;
        MoveCombatantDirect(p, tile, candidates[rng.Generate(candidates.Count)]);
        return true;
    }

    bool TryInsaneAttack(ICombatParticipant p, IRandom rng)
    {
        bool ranged = RangedUsable(p);
        var candidates = new List<ICombatParticipant>();
        foreach (var other in _mobs)
        {
            if (other == null || LifePoints(other) <= 0 || _removed.Contains(other)) continue;
            if (ReferenceEquals(other, p) && !ranged) continue; // CMB-CRIT-01: self = same instance (SheetId collides for same-type monsters)
            if (!ranged && !IsAdjacent(p, other)) continue;
            candidates.Add(other);
        }

        if (candidates.Count == 0)
            return false;
        ApplyMeleeAttack(p, candidates[rng.Generate(candidates.Count)]);
        return true;
    }

    /// <summary>
    /// Monster fight predicate (fcn.0004fb63 → behaviour table 0x13e1f0; variant by the
    /// MONCHAR strategy byte sheet+0x0C): the base morale formula (fcn.00051506) is
    /// flee when (deadMonsterPct + ownLostLpPct)/2 >= Morale. Variants: 2 = flees once
    /// any monster has died; 7 = fights only while monsters >= party AND LP% >=
    /// (row+1)·25; 8 = caster stay-back (approximated by the base formula). Class-bit
    /// 0x80 creatures never flee.
    /// </summary>
    bool MoraleBroken(ICombatParticipant m)
    {
        var sheet = m?.Effective;
        if (sheet == null)
            return false;

        int row = Math.Max(0, TileOf(m)) / SavedGame.CombatColumns;
        return CombatFormulas.MoraleBroken(
            classBits: sheet.UnknownE,
            strategy: sheet.UnkownC,
            livingMonsters: LiveParticipants(forParty: false).Count(),
            totalMonsters: _initialMonsterCount,
            livingParty: LiveParticipants(forParty: true).Count(),
            lp: LifePoints(m),
            maxLp: sheet.Combat?.LifePoints?.Max ?? 1,
            row: row,
            morale: sheet.Morale);
    }

    /// <summary>
    /// RangedUsable (fcn.000513bf): a LongRangeWeapon in the weapon hand whose AmmoType
    /// is intrinsic (0) or matched by a non-broken Ammo item in any equipment slot.
    /// </summary>
    bool RangedUsable(ICombatParticipant p)
    {
        var slot = p?.Effective?.Inventory?.RightHand;
        if (slot == null || slot.Item.Type != AssetType.Item)
            return false;
        var weapon = Assets.LoadItem(slot.Item);
        if (weapon?.TypeId != UAlbion.Formats.Assets.Inv.ItemType.LongRangeWeapon)
            return false;
        if (weapon.AmmoType == UAlbion.Formats.Assets.Inv.AmmunitionType.Intrinsic)
            return true;

        // Matching ammo can be in the BACKPACK, not just an equipped slot — Albion has no
        // dedicated ammo body-slot, arrows/bolts live in the pack and the bow draws from
        // them (RE 5A: "backpack stacks refill the equipped slot, so the backpack depletes
        // first"). Must scan the whole inventory exactly like CountAmmo — the old
        // body-parts-only check reported a bow+pack-arrows loadout as unusable, silently
        // downgrading every ranged attacker to a melee approach move.
        foreach (var eq in p.Effective.Inventory.EnumerateAll())
        {
            if (eq == null || eq.Item.Type != AssetType.Item || (eq.Flags & UAlbion.Formats.Assets.Inv.ItemSlotFlags.Broken) != 0)
                continue;
            var item = Assets.LoadItem(eq.Item);
            if (item?.TypeId == UAlbion.Formats.Assets.Inv.ItemType.Ammo && item.AmmoType == weapon.AmmoType)
                return true;
        }
        return false;
    }

    /// <summary>Total matching ammo available (equipped + backpack stacks) for the strike loop.</summary>
    int CountAmmo(ICombatParticipant p)
    {
        var slot = p?.Effective?.Inventory?.RightHand;
        if (slot == null || slot.Item.Type != AssetType.Item)
            return 0;
        var weapon = Assets.LoadItem(slot.Item);
        if (weapon == null)
            return 0;
        if (weapon.AmmoType == UAlbion.Formats.Assets.Inv.AmmunitionType.Intrinsic)
            return int.MaxValue; // self-sufficient (a flag-0x10 weapon consumes itself via the charge path)

        int total = 0;
        foreach (var s in p.Effective.Inventory.EnumerateAll())
        {
            if (s == null || s.Item.Type != AssetType.Item || (s.Flags & UAlbion.Formats.Assets.Inv.ItemSlotFlags.Broken) != 0)
                continue;
            var item = Assets.LoadItem(s.Item);
            if (item?.TypeId == UAlbion.Formats.Assets.Inv.ItemType.Ammo && item.AmmoType == weapon.AmmoType)
                total += (int)s.Amount;
        }
        return total;
    }

    /// <summary>
    /// Consume one round of ammo (fcn.0004f3e2/fcn.0004f4da: backpack stacks refill the
    /// equipped slot, so the backpack depletes first). Party members only — monster
    /// inventories are transient clones (their reserve is tracked by the strike loop).
    /// </summary>
    void ConsumeAmmo(ICombatParticipant p)
    {
        if (p?.SheetId.Type != AssetType.PartySheet)
            return;
        var slot = p.Effective?.Inventory?.RightHand;
        if (slot == null || slot.Item.Type != AssetType.Item)
            return;
        var weapon = Assets.LoadItem(slot.Item);
        if (weapon == null || weapon.AmmoType == UAlbion.Formats.Assets.Inv.AmmunitionType.Intrinsic)
            return;

        Raise(new ConsumeAmmoEvent(new PartyMemberId(AssetType.PartyMember, p.SheetId.Id), weapon.AmmoType));
    }

    /// <summary>
    /// Move a combatant to an empty tile. Rules RE'd from MAIN.EXE fcn.0004d85b
    /// (docs/re/RE_COMBAT.md "Punch-list RE" item 2): range = clamp(Speed/30, 1, 3) tiles,
    /// Chebyshev distance (8-directional); only the DESTINATION tile must be empty
    /// (intermediate occupancy is ignored); party members may only stand in the bottom
    /// two rows, monsters in rows 0..CombatRowsForMobs.
    /// </summary>
    void MoveCombatant(ICombatParticipant mover, int targetTile)
    {
        if (mover == null || targetTile < 0 || targetTile >= _tiles.Length)
            return;

        int oldTile = System.Array.IndexOf(_tiles, mover);
        int speed = mover.Effective?.Attributes?.Speed?.Current ?? 0;
        int range = Math.Clamp(speed / 30, 1, 3);
        int dx = Math.Abs(targetTile % SavedGame.CombatColumns - oldTile % SavedGame.CombatColumns);
        int dy = Math.Abs(targetTile / SavedGame.CombatColumns - oldTile / SavedGame.CombatColumns);
        int targetRow = targetTile / SavedGame.CombatColumns;
        bool rowAllowed = IsParty(mover)
            ? targetRow >= SavedGame.CombatRowsForMobs                       // party: bottom rows only
            : targetRow <= SavedGame.CombatRowsForMobs;                      // monsters: rows 0..3 (may advance one row into the party zone)

        if (Math.Max(dx, dy) > range || !rowAllowed)
        {
            Info($"[Combat] {mover.SheetId} move to {targetTile} refused (range {range}, row ok {rowAllowed})");
            ShowCombatMessage(Base.SystemText.CombatMsg_MoveWasBlocked); // SYSTEXTS 443
            return;
        }

        if (_tiles[targetTile] != null && LifePoints(_tiles[targetTile]) > 0)
        {
            Info($"[Combat] {mover.SheetId} can't move to occupied tile {targetTile}");
            ShowCombatMessage(Base.SystemText.CombatMsg_MoveWasBlocked); // SYSTEXTS 443
            return;
        }

        if (oldTile >= 0)
        {
            _tiles[oldTile] = null;
            _tiles[targetTile] = mover;
            ShowCombatMessage(Base.SystemText.CombatMsg_XIsMoving, mover); // SYSTEXTS 444
            Info($"[Combat] {mover.SheetId} moves from tile {oldTile} to {targetTile}");
            TraceLog.Emit("combat_move", ("actor", mover.SheetId), ("from", oldTile), ("to", targetTile));
            Raise(new CombatWalkEvent(oldTile, [targetTile]));
        }

        if (_traps.TryGetValue(targetTile, out var trapDamage))
        {
            _traps.Remove(targetTile);
            Info($"[Combat] {mover.SheetId} triggers a trap on tile {targetTile} for {trapDamage} damage");
            ApplyDirectDamage(mover, trapDamage);
        }
    }

    /// <summary>
    /// Effective weapon/crit skill for combat rolls: Effective sheet skill (equipment
    /// bonuses already merged) + Berserk's battle buff, halved for weapon skills when
    /// Blind (fcn.00035fd5).
    /// </summary>
    static int EffectiveSkillFor(ICombatParticipant p, CombatBuffs.BuffKind buffKind, bool isWeaponSkill)
    {
        int skill = buffKind switch
        {
            CombatBuffs.BuffKind.CloseCombatSkill  => p?.Effective?.Skills?.CloseCombat?.Current ?? 0,
            CombatBuffs.BuffKind.RangedCombatSkill => p?.Effective?.Skills?.RangedCombat?.Current ?? 0,
            CombatBuffs.BuffKind.CritSkill         => p?.Effective?.Skills?.CriticalChance?.Current ?? 0,
            _ => 0
        };
        skill += CombatBuffs.Bonus(p, buffKind);
        bool blind = ((p?.Effective?.Combat?.Conditions ?? 0) & UAlbion.Formats.Assets.Sheets.PlayerConditions.Blind) != 0;
        return DamageCalculator.EffectiveSkill(skill, isWeaponSkill, blind);
    }

    /// <summary>
    /// Live enemies of the given combatant in GRID ORDER (row-major over the tile array)
    /// — the original's ForEachTargetTile iteration order (RE 5B fcn.0005fb21).
    /// </summary>
    IEnumerable<ICombatParticipant> EnumerateTilesRowMajor(ICombatParticipant enemyOf)
    {
        bool casterIsParty = IsParty(enemyOf);
        for (int i = 0; i < _tiles.Length; i++)
        {
            var p = _tiles[i];
            if (p == null || LifePoints(p) <= 0)
                continue;
            if (IsParty(p) == casterIsParty)
                continue;
            yield return p;
        }
    }

    /// <summary>Active-spell percent for party combatants (0 for monsters — the table is party-only).</summary>
    int LookupActiveSpellPct(ICombatParticipant p, int type)
        => p?.SheetId.Type == AssetType.PartySheet
            ? TryResolve<IGameState>()?.GetActiveSpellPct(new PartyMemberId(AssetType.PartyMember, p.SheetId.Id), type) ?? 0
            : 0;

    /// <summary>True when the combatant's weapon hand holds a LongRangeWeapon (ItemType 6).</summary>
    bool HasRangedWeapon(ICombatParticipant p)
    {
        var slot = p?.Effective?.Inventory?.RightHand;
        if (slot == null || slot.Item.Type != AssetType.Item)
            return false;
        return Assets.LoadItem(slot.Item)?.TypeId == UAlbion.Formats.Assets.Inv.ItemType.LongRangeWeapon;
    }

    void ApplyMeleeAttack(ICombatParticipant attacker, ICombatParticipant defender)
    {
        var a = attacker?.Effective?.Combat;
        var d = defender?.Effective?.Combat;
        if (a == null || d == null || d.LifePoints == null)
            return;

        var rng = Resolve<IRandom>();

        // Weapon-type gate: a LongRangeWeapon (ItemType 6) in the weapon hand routes the
        // strike through the RANGED callback semantics (fcn.0004f057) — the to-hit roll
        // uses LongRangeCombat instead of CloseRangeCombat. Ammunition (AmmoType match +
        // one round consumed per strike before the to-hit roll) is handled in
        // ResolveAttackAction via RangedUsable/CountAmmo/ConsumeAmmo (RE 5A).
        bool ranged = HasRangedWeapon(attacker);

        // 1. TO-HIT: the attacker's weapon skill vs 100 (RE'd from the attack completion
        // callbacks fcn.0004eac1/fcn.0004f057 — RollSkill fcn.00035bdc). There is NO
        // defender-side evasion: the only defender check in the original is dead code.
        int weaponSkill = EffectiveSkillFor(
            attacker,
            ranged ? CombatBuffs.BuffKind.RangedCombatSkill : CombatBuffs.BuffKind.CloseCombatSkill,
            isWeaponSkill: true);
        if (!DamageCalculator.PercentRoll(weaponSkill, rng.Generate(100)))
        {
            TraceLog.Emit("attack_miss",
                ("attacker", attacker.SheetId),
                ("defender", defender.SheetId),
                ("skill", weaponSkill));
            Raise(new CombatHitEvent(TileOf(defender), 0, false, false)); // miss — shows "0"
            return;
        }

        // 2. Equipment wear (fcn.0004f920): every swing that passes the to-hit roll wears
        // the attacker's weapon and the defender's chest + head pieces (break-rate vs 1000).
        RollEquipmentBreak(attacker, UAlbion.Formats.Assets.Inv.ItemSlotId.RightHand, rng);
        RollEquipmentBreak(defender, UAlbion.Formats.Assets.Inv.ItemSlotId.Chest, rng);
        RollEquipmentBreak(defender, UAlbion.Formats.Assets.Inv.ItemSlotId.Head, rng);

        // 3. CRITICAL HIT: CriticalHit skill vs 100 → a LETHAL hit (damage = the target's
        // current LP), not a multiplier; blocked entirely by the target's crit-immunity
        // flag (sheet+0x0E & 0x80 — Ai's bodies, the named bosses and Kamulos).
        int adjusted;
        bool crit = false;
        bool critImmune = ((defender.Effective?.UnknownE ?? 0) & 0x80) != 0;
        int critSkill = EffectiveSkillFor(attacker, CombatBuffs.BuffKind.CritSkill, isWeaponSkill: false);
        if (!critImmune && DamageCalculator.PercentRoll(critSkill, rng.Generate(100)))
        {
            crit = true;
            adjusted = Math.Max(1, LifePoints(defender));
        }
        else
        {
            // 4. Damage roll (fcn.0004ee3b): attacker damage and defender protection varied
            // independently by 50..100 %, then subtracted. delta == 0 is "hit but fully
            // absorbed" (the original plays sound 451 — distinct from the to-hit miss 452).
            // Attacker damage includes Strength/25 per fcn.0004ee3b at +0x29.
            int atkRoll = rng.Generate(51);
            int defRoll = rng.Generate(51);
            int strength = (attacker.Effective?.Attributes?.Strength?.Current ?? 0)
                           + CombatBuffs.Bonus(attacker, CombatBuffs.BuffKind.Strength);
            int rawAtk = DamageCalculator.TotalAttackWithStrength(a, strength)
                         + CombatBuffs.Bonus(attacker, CombatBuffs.BuffKind.Attack);
            int rawDef = DamageCalculator.TotalDefense(d)
                         + CombatBuffs.Bonus(defender, CombatBuffs.BuffKind.Defense);
            // MagicShield/PersonalProtection: the active-spell type-1 percentage
            // MULTIPLIES defense (fcn.0004ee3b: rawDef += rawDef·pct/100). The table is
            // party-only and persists across battles, decaying hourly (RE 5B).
            if (defender.SheetId.Type == AssetType.PartySheet)
            {
                int shieldPct = TryResolve<IGameState>()?.GetActiveSpellPct(
                    new PartyMemberId(AssetType.PartyMember, defender.SheetId.Id), 1) ?? 0;
                rawDef += rawDef * shieldPct / 100;
            }
            int variedAtk = DamageCalculator.VaryDamage(rawAtk, atkRoll);
            int variedDef = DamageCalculator.VaryDamage(rawDef, defRoll);
            adjusted = Math.Max(0, variedAtk - variedDef);

            if (adjusted <= 0)
            {
                TraceLog.Emit("attack_absorbed",
                    ("attacker", attacker.SheetId),
                    ("defender", defender.SheetId),
                    ("varied_atk", variedAtk),
                    ("varied_def", variedDef));
                Raise(new CombatHitEvent(TileOf(defender), 0, false, false)); // absorbed — shows "0"
                return;
            }
        }

        adjusted = ApplyDebugDamageOverride(defender, adjusted);
        int baseDamage = adjusted;

        var amount = (ushort)Math.Min(ushort.MaxValue, adjusted);
        var current = LifePoints(defender);
        var next = Math.Max(0, current - amount);
        _liveHp[defender] = next;

        // Also route through the data-change pipeline so any persistent sheet (party members
        // resolved via GameState.Sheets) updates and SheetApplier.LifeChecks fires
        // Unconscious / DeathEvent / leader-handoff. For transient monster clones the
        // TargetId mapping is null and the _liveHp shadow above already records the damage.
        var target = TryToTarget(defender);
        if (target != null)
            Raise(new DataChangeEvent(target.Value, ChangeProperty.Health, NumericOperation.SubtractAmount, amount));

        Info($"{attacker.SheetId} hits {defender.SheetId} for {amount} damage (HP {next}/{d.LifePoints.Max})");
        Raise(new CombatHitEvent(TileOf(defender), amount, next == 0, false));
        if (next == 0)
            RemoveMonsterCorpse(defender);

        TraceLog.Emit("attack_hit",
            ("attacker", attacker.SheetId),
            ("defender", defender.SheetId),
            ("attack",   DamageCalculator.TotalAttack(a)),
            ("defense",  DamageCalculator.TotalDefense(d)),
            ("base",     baseDamage),
            ("crit",     crit ? 1 : 0),
            ("damage",   amount),
            ("hp",       next),
            ("max",      d.LifePoints.Max));

        // Post-strike final-boss surrender check (the WIN condition). Covers melee + ranged since
        // both route through here.
        TryBossSurrender(attacker);
    }

    // Final-boss "asks for surrender" = combat outcome 4 = the canonical WIN (docs/re/RE_ASK_SURRENDER.md).
    // The final AI is unkillable by design; instead, after a behaviour-strategy-9 monster (MONCHAR
    // strategy byte, sheet UnkownC == 9 — the unique surrender behaviour, table row 8) lands a hit,
    // if the party has been downed to <= max(1, partySize-2) conscious members it surrenders. Only
    // that one boss behaviour can trigger it, so normal fights are unaffected. Drives
    // CombatResult.Surrender → CombatManager plays the endgame terminal (B2/B3).
    void TryBossSurrender(ICombatParticipant attacker)
    {
        if (_combatEnded || attacker == null || attacker.SheetId.Type == AssetType.PartySheet)
            return;
        if ((attacker.Effective?.UnkownC ?? 0) != 9)
            return;

        int partySize = _mobs.Count(IsParty);
        if (partySize == 0)
            return;
        int conscious = LiveParticipants(forParty: true).Count(); // LP>0, not removed = conscious
        if (!CombatFormulas.ShouldRequestSurrender(partySize, conscious))
            return;

        Info($"[Combat] {attacker.SheetId} requests surrender ({conscious}/{partySize} conscious) — party wins");
        TraceLog.Emit("boss_surrender", ("boss", attacker.SheetId), ("conscious", conscious), ("partySize", partySize));
        Raise(new EndCombatEvent(CombatResult.Surrender));
        HandleCombatEnd(CombatResult.Surrender); // Raise() skips own handlers
    }

    /// <summary>
    /// Equipment wear roll, RE'd from MAIN.EXE fcn.0004f920 (corrected by RE batch 4 —
    /// there is NO item morph): PercentRoll(item break-rate, 1000) per connecting swing;
    /// on success the slot is flagged broken (item id unchanged) and the message shown.
    /// The original then moves the broken item to the post-combat LOOT LIST
    /// (fcn.000665ce = AppendSlotToLootList) and empties the slot; we keep it equipped
    /// with the Broken flag instead — a DELIBERATE equivalent-outcome deviation (the
    /// player keeps the item either way; RepairItem clears the flag). Monster drops DO
    /// go through the loot window. Party members only: monster kit isn't persistent.
    /// </summary>
    void RollEquipmentBreak(ICombatParticipant p, UAlbion.Formats.Assets.Inv.ItemSlotId slotId, IRandom rng)
    {
        if (p?.SheetId.Type != AssetType.PartySheet)
            return;

        var inv = p.Effective?.Inventory;
        var slot = slotId switch
        {
            UAlbion.Formats.Assets.Inv.ItemSlotId.RightHand => inv?.RightHand,
            UAlbion.Formats.Assets.Inv.ItemSlotId.Chest     => inv?.Chest,
            UAlbion.Formats.Assets.Inv.ItemSlotId.Head      => inv?.Head,
            _ => null
        };
        if (slot == null || slot.Item.IsNone || slot.Item.Type != AssetType.Item)
            return;
        if ((slot.Flags & UAlbion.Formats.Assets.Inv.ItemSlotFlags.Broken) != 0)
            return;

        var item = Assets.LoadItem(slot.Item);
        if (item == null || !DamageCalculator.PercentRoll(item.BreakRate, rng.Generate(1000)))
            return;

        Info($"[Combat] {p.SheetId}'s {item.Id} broke (rate {item.BreakRate}/1000)");
        TraceLog.Emit("item_broke", ("owner", p.SheetId), ("item", item.Id), ("slot", slotId));
        Raise(new BreakInventorySlotEvent(new PartyMemberId(AssetType.PartyMember, p.SheetId.Id), slotId));
        // The original moves the broken item to the post-combat loot list (it leaves the
        // body slot); we keep it equipped+Broken for repairability, so don't add to loot.
    }
}
