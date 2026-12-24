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

// The orders of the player for the next round
public partial class Battle
{
    // "Advance party": queue a one-row-forward Move for every live party member whose forward
    // tile is currently free. Routed through OnQueueAction so the claim mask applies (two
    // members can never book the same destination). Front-most members are processed first.
    void AdvanceParty()
    {
        foreach (var p in LiveParticipants(forParty: true).OrderBy(TileOf).ToList())
        {
            int tile = TileOf(p);
            if (tile < 0) continue;
            int target = tile - SavedGame.CombatColumns; // one row toward the enemy
            if (target < 0) continue;
            // Don't advance a member whose forward tile leaves the party rows — it would be
            // rejected at execution with a spurious "move blocked" message. Front-liners stay.
            if (target / SavedGame.CombatColumns < SavedGame.CombatRowsForMobs) continue;
            if (_tiles[target] != null && LifePoints(_tiles[target]) > 0) continue;
            // Direct call, not Raise — the exchange skips a sender's own subscriptions.
            OnQueueAction(new QueueCombatActionEvent(p.SheetId, CombatAction.Move, target));
        }
    }

    void OnQueueAction(QueueCombatActionEvent e)
    {
        // Move claim mask (RE 5A, player Move UI 0x56c1a): the original's picker excludes
        // tiles already claimed by queued same-team moves (candidates &= ~fcn.0004db61),
        // so two members can never book the same destination. Refuse the pick with the
        // "no valid move" sound 442 and leave the member's previous order intact.
        if (e.Action == CombatAction.Move && e.TargetTile >= 0)
        {
            foreach (var kvp in _pendingActions)
            {
                if (kvp.Key == e.Actor || kvp.Value.Action != CombatAction.Move)
                    continue;
                if (kvp.Value.TargetTile == e.TargetTile)
                {
                    Info($"[Combat] {e.Actor} move to {e.TargetTile} refused (already claimed by {kvp.Key})");
                    // SYSTEXTS 442 "nowhere to move" — a message, not a sample (docs/re/RE_COMBATAUDIO.md:
                    // the original's 0x56cb2 refusal is a direct ShowSystemMessage).
                    ShowCombatMessage(Base.SystemText.CombatMsg_NowhereToMove);
                    return;
                }
            }
        }

        _pendingActions[e.Actor] = e;
        RefreshTargetHighlights();
    }

    // Show, on the combat grid, which tile each queued action will hit — so the player can see
    // who they've ordered an attack/spell against before committing the round (#9). Recomputes
    // the full set each time so changing one member's order keeps the display consistent.
    void RefreshTargetHighlights()
    {
        Raise(new CombatTargetHighlightEvent(-1)); // clear all
        foreach (var kvp in _pendingActions)
        {
            var actor = _mobs.FirstOrDefault(m => m?.SheetId == kvp.Key);
            if (actor == null) continue;
            int tile = DisplayTargetTile(actor, kvp.Value);
            if (tile >= 0)
                Raise(new CombatTargetHighlightEvent(tile));
        }
    }

    // The tile a queued action will affect, for the planning-phase target marker. Mirrors the
    // execution-time target selection (ResolveAttackAction): explicit tile wins; melee otherwise
    // auto-targets the adjacent enemy; ranged the first live enemy. None/Retreat have no target.
    int DisplayTargetTile(ICombatParticipant actor, QueueCombatActionEvent action)
    {
        switch (action.Action)
        {
            case CombatAction.None:
            case CombatAction.Retreat:
                return -1;

            case CombatAction.Move:
                return action.TargetTile; // the destination tile

            case CombatAction.Melee:
            {
                if (action.TargetTile >= 0 && action.TargetTile < _tiles.Length
                    && _tiles[action.TargetTile] != null && LifePoints(_tiles[action.TargetTile]) > 0)
                    return action.TargetTile;
                var auto = RangedUsable(actor) ? LiveParticipants(forParty: false).FirstOrDefault() : AdjacentEnemy(actor);
                return TileOf(auto);
            }

            default: // CastSpell / UseItem etc. — use the chosen target tile if any
                return action.TargetTile;
        }
    }

    static readonly QueueCombatActionEvent DefaultAction = new(default, CombatAction.Melee, -1);

    /// <summary>
    /// Look up the action queued for this combatant, or the default (Melee, no explicit
    /// target). Clears the entry so each queued choice applies exactly once — matches
    /// Albion's per-round action selection.
    /// </summary>
    QueueCombatActionEvent ConsumePendingAction(ICombatParticipant p)
    {
        if (p?.SheetId == null) return DefaultAction;
        if (_pendingActions.TryGetValue(p.SheetId, out var choice))
        {
            _pendingActions.Remove(p.SheetId);
            return choice;
        }
        return DefaultAction;
    }
}
