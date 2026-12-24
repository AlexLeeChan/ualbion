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

/// <summary>
/// Contains the logical state of a battle
/// The top-level combat UI is handled by <see cref="CombatDialog"/>
/// </summary>
public partial class Battle : GameComponent, IReadOnlyBattle
{
    readonly MonsterGroupId _groupId;
    readonly List<ICombatParticipant> _mobs = [];
    readonly List<ICombatParticipant> _corpses = [];
    readonly ICombatParticipant[] _tiles = new ICombatParticipant[SavedGame.CombatRows * SavedGame.CombatColumns];
    // Battle-scoped HP shadow keyed by SheetId. Avoids the Effective-vs-underlying ambiguity:
    // party members have their Effective snapshot recomputed per frame, while monsters are
    // transient clones that aren't in GameState.Sheets so DataChangeEvent can't reach them.
    // CMB-CRIT-01: keyed by the participant INSTANCE, not SheetId. Same-type monsters share a
    // SheetId (the cloned monster type id), so keying these per-battle shadows by SheetId made
    // every duplicate monster share one HP/SP/condition/removed entry — damage, status and death
    // leaked across the whole rank. Reference identity is unique per combatant and stable across
    // moves (CombatPosition can change). Party members are also distinct instances.
    readonly Dictionary<ICombatParticipant, int> _liveHp = [];
    // Queued per-character actions (chosen by player via context menu before the round
    // begins). Members not in this map fall through to default Melee — matches Albion's
    // "leave defaults" behaviour when the player doesn't explicitly set actions.
    readonly Dictionary<SheetId, QueueCombatActionEvent> _pendingActions = [];
    // Damage traps placed by trap/mine spells, keyed by tile index. Triggered when a
    // combatant moves onto the tile (MoveCombatant); single-use like the original's.
    readonly Dictionary<int, int> _traps = [];
    // SP shadow for MONSTERS (transient clones DataChangeEvent can't reach) — party
    // members read/write their persistent sheets via Mana events instead. Without this,
    // monster casts never drained SP and repeated casts were free.
    readonly Dictionary<ICombatParticipant, int> _liveSp = []; // CMB-CRIT-01: per-instance key
    // Condition shadow for MONSTERS — status spells (Sleep/Paralyse/Blind/Panic) must land on
    // enemies too, but monster clones aren't in GameState.Sheets so ChangeStatusEvent can't
    // reach them. Party conditions live on their Effective sheet; monster conditions live here.
    readonly Dictionary<ICombatParticipant, UAlbion.Formats.Assets.Sheets.PlayerConditions> _liveConditions = []; // CMB-CRIT-01: per-instance key
    // Combatants removed from the battle (fled via Retreat — fcn.0004b49e); excluded
    // from LiveParticipants. _fledParty drives the "party escaped" outcome.
    readonly HashSet<ICombatParticipant> _removed = []; // CMB-CRIT-01: per-instance key
    bool _fledParty;
    int _initialMonsterCount;

    // XP pool: each kill adds the monster sheet's ExperienceReward (offset 0x20); on
    // victory every LIVING party member receives max(1, total/livingCount) — RE'd from
    // MAIN.EXE (pool at 0x15f104), see docs/re/RE_COMBAT.md "Punch-list RE" item 3. No factor.
    int _xpPool;

    public IReadOnlyList<ICombatParticipant> Mobs { get; }
    public event Action Complete;

    public Battle(MonsterGroupId groupId, SpriteId backgroundId)
    {
        // Handles EXTERNAL end_combat raises (debug menu, scripts). Battle's own
        // CheckBattleOver calls HandleCombatEnd directly because Raise() skips the
        // sender's handlers — without the direct call, natural victories leave the
        // battle subscribed and the combat scene pushed forever.
        On<EndCombatEvent>(e => HandleCombatEnd(e.Result));
        OnAsync<BeginCombatRoundEvent>(BeginRoundAsync);
        OnAsync<ObserveCombatEvent>(Observe);
        On<QueueCombatActionEvent>(OnQueueAction);
        On<CombatAdvancePartyEvent>(_ => AdvanceParty());
        On<CombatDamageEvent>(OnCombatDamage);

        _groupId = groupId;
        Mobs = _mobs;
        AttachChild(new CombatActionPicker());
        AttachChild(new CombatAudio());
        AttachChild(new BattleView(this)); // the animated battle scene (backdrop + monster sprites)

        // The painted combat backdrop is the original's 360x192 blit at (0,0) (the status
        // bar covers the bottom 48 UI pixels). It renders through the UI sprite path
        // (NoDepthTest) — the world keeps drawing in its own passes underneath, and a
        // world-space Sprite at a high layer corrupts the 3D billboard batches, so the UI
        // element is the safe mechanism. It must draw at BattleView.BackdropLayer: BELOW
        // the battle-view monster sprites (which sit just under the UI band) — at
        // DrawLayer.Interface it would cover them, leaving only speckles through the
        // backdrop's index-0 holes. Stretching to the full 360x240 would also be wrong:
        // the projection's horizon is y=96 of the 192-high image.
        // ZeroOpaque: the original's background blit is unmasked — its palette-index-0
        // pixels are solid black, not holes (without this the map scene shows through
        // the backdrop's dark areas as colour speckles).
        AttachChild(new UAlbion.Game.Gui.Controls.UiFixedPositionElement(
            backgroundId,
            new UAlbion.Core.Rectangle(0, 0, 360, 192),
            BattleView.BackdropLayer,
            SpriteKeyFlags.ZeroOpaque));
    }

    AlbionTask Observe(ObserveCombatEvent _) =>
        WithFrozenClock(this, async x =>
        {
            Raise(new CombatDialog.ShowCombatDialogEvent(false));
            var dlg = x.AttachChild(new InvisibleWaitForClickDialog());
            await dlg.Task;
            Raise(new CombatDialog.ShowCombatDialogEvent(true));
        });

    // Diagnostic kill-injection (see CombatDamageEvent): routes through the real
    // ApplyDirectDamage path (death → RemoveMonsterCorpse → CollectMonsterLoot), then runs
    // the normal victory check so the loot pipeline fires exactly as it would after a strike.
    void OnCombatDamage(CombatDamageEvent e)
    {
        if (_combatEnded)
            return;

        if (e.Tile < 0)
        {
            foreach (var m in LiveParticipants(forParty: false).ToList())
                ApplyDirectDamage(m, e.Amount);
        }
        else if (e.Tile < _tiles.Length && _tiles[e.Tile] != null)
        {
            ApplyDirectDamage(_tiles[e.Tile], e.Amount);
        }

        CheckBattleOver(
            LiveParticipants(forParty: true).Count(),
            LiveParticipants(forParty: false).Count());
    }

    // Playback pacing: how long the active-combatant highlight shows before the action
    // resolves, and how long the result (damage flash / number) stays before the next turn.
    const float TurnDelaySeconds = 0.3f;
    const float TurnResultDelaySeconds = 0.5f;

    bool _roundInProgress;

    async AlbionTask BeginRoundAsync(BeginCombatRoundEvent _)
    {
        // Resolve exactly ONE round per invocation — the original runs a single round each
        // time the player confirms, then returns to the planning grid. Combatants act in
        // initiative order (highest Speed first) — matches the original engine's
        // fcn.0004c3f5 builder which sorts the combatant table descending by sheet
        // attribute #3 (Speed).
        //
        // Re-entrancy guard: playback awaits wall-clock timers, so a second
        // begin_combat_round arriving mid-round would interleave two resolutions (and
        // crash with a null Exchange if the first ends the battle while the second is
        // suspended). One round at a time.
        if (_roundInProgress || _combatEnded)
            return;
        _roundInProgress = true;
        Raise(new CombatTargetHighlightEvent(-1)); // planning marks clear as the round executes
        try
        {
            await RunRound();
        }
        finally
        {
            _roundInProgress = false;
        }
    }

    async AlbionTask RunRound()
    {
        var partyAlive = LiveParticipants(forParty: true).ToList();
        var mobsAlive  = LiveParticipants(forParty: false).ToList();
        if (CheckBattleOver(partyAlive.Count, mobsAlive.Count))
            return;

        foreach (var (attacker, isParty) in OrderByInitiative(partyAlive, mobsAlive))
        {
            if (Exchange == null || _combatEnded) return; // detached mid-playback
            if (LifePoints(attacker) <= 0) continue; // killed earlier this round
            if (!CanAct(attacker))
            {
                // The original announces why the turn is lost (SYSTEXTS 762..773 via
                // fcn.000363c2) — show the line and give the player a beat to read it.
                var conds = Conditions(attacker);
                var message = ConditionMessage(conds);
                if (message != null)
                {
                    ShowCombatMessage(message.Value, attacker);
                    await RaiseA(new WallClockTimerEvent(TurnDelaySeconds));
                }
                continue;
            }

            // Playback: highlight whose turn it is, give the player a beat to register it,
            // resolve the action (which raises CombatHitEvents), then pause on the result.
            Raise(new CombatTurnHighlightEvent(TileOf(attacker)));
            await RaiseA(new WallClockTimerEvent(TurnDelaySeconds));
            if (Exchange == null || _combatEnded) return;

            var awake = AwakePartyMembers();
            await TakeTurnWithScripts(attacker, isParty);
            if (Exchange == null || _combatEnded) return;
            await AnnounceFallenMembers(awake);
            if (Exchange == null || _combatEnded) return;
            await RaiseA(new CheckLeaderEvent()); // The round goes on when there is a leader again
            // The turn itself may end the battle (kill, retreat, boss surrender -> endgame):
            // HandleCombatEnd detaches this component, and RaiseA on a detached component
            // throws NRE — re-check before the post-turn pause.
            if (Exchange == null || _combatEnded) return;
            await RaiseA(new WallClockTimerEvent(TurnResultDelaySeconds));
            if (Exchange == null || _combatEnded) return;

            if (!LiveParticipants(forParty: true).Any() || !LiveParticipants(forParty: false).Any())
                break;
        }

        if (Exchange == null || _combatEnded)
            return;

        Raise(new CombatTurnHighlightEvent(-1));

        // End-of-round status decay. Only handles transient combat conditions whose
        // duration semantics are unambiguous: Asleep wakes up after a round of taking
        // hits (we always clear here rather than gating on damage, because nothing
        // wakes a sleeping target if no-one attacks them in a 1v1 stunlock). Permanent
        // conditions (Unconscious, Poisoned, Paralysed, etc.) are deliberately left
        // alone — clearing them speculatively would corrupt the original engine's
        // pacing. See docs/re/RE_COMBAT.md Phase 2.6 for the full per-condition tick table.
        DecaySleepOnAllCombatants();
        CombatBuffs.TickRound();

        CheckBattleOver(
            LiveParticipants(forParty: true).Count(),
            LiveParticipants(forParty: false).Count());
    }

    // Scripts can prevent party members from casting, see EventAction
    async AlbionTask TakeTurnWithScripts(ICombatParticipant attacker, bool isParty)
    {
        var spell = isParty
            && _pendingActions.TryGetValue(attacker.SheetId, out var pending)
            && pending.Action is CombatAction.CastSpell or CombatAction.CastSchool5 or CombatAction.CastSchool6
                ? Assets.LoadSpell(_pendingActions[attacker.SheetId].Spell)
                : null;

        if (spell == null)
        {
            TakeTurn(attacker, forParty: isParty);
            return;
        }

        var caster = new PartyMemberId(AssetType.PartyMember, attacker.SheetId.Id);
        var cast = await Resolve<IEventActionManager>().Perform(EventAction.ForSpell(ActionType.CombatSpell, spell, caster, () =>
        {
            TakeTurn(attacker, forParty: true);
            return AlbionTask.FromResult(true);
        }));

        if (!cast)
            _pendingActions.Remove(attacker.SheetId); // The turn is lost
    }

    List<PartyMemberId> AwakePartyMembers()
    {
        var state = Resolve<IGameState>();
        return Resolve<IParty>().StatusBarOrder
            .Select(x => x.Id)
            .Where(x => (state.GetSheet(x.ToSheet())?.Combat.LifePoints.Current ?? 0) > 0)
            .ToList();
    }

    async AlbionTask AnnounceFallenMembers(List<PartyMemberId> before)
    {
        var after = AwakePartyMembers();
        foreach (var id in before)
        {
            if (after.Contains(id))
                continue;

            await Resolve<IEventActionManager>().Perform(new EventAction(ActionType.CombatantDies)
            {
                Actor = ActionActor.PartyMember,
                ActorId = id,
                InCombat = true
            });

            if (Exchange == null || _combatEnded) return;
        }
    }

    bool CheckBattleOver(int partyAlive, int mobsAlive)
    {
        if (partyAlive == 0)
        {
            // Outcome codes per fcn.0004b256 (0x15f112): 2 = "party escaped" when no
            // active party member remains but someone has fled; 3 = defeat otherwise.
            var result = _fledParty ? CombatResult.Retreat : CombatResult.PartyKilled;
            Raise(new EndCombatEvent(result));
            HandleCombatEnd(result); // Raise() skips own handlers
            return true;
        }
        if (mobsAlive == 0)
        {
            Raise(new EndCombatEvent(CombatResult.Victory));
            HandleCombatEnd(CombatResult.Victory); // Raise() skips own handlers
            return true;
        }
        return false;
    }

    bool _combatEnded;

    /// <summary>
    /// Called when a save is loaded / new game starts while a battle is live. No XP, loot or condition processing:
    /// the incoming game state supersedes the battle. Whoever waits for its end waits in vain.
    /// </summary>
    public void Abort() => _combatEnded = true;

    void HandleCombatEnd(CombatResult result)
    {
        if (_combatEnded) // Guard against double-handling (external raise + direct call)
            return;
        _combatEnded = true;

        if (result == CombatResult.Victory)
        {
            AwardExperience();
            if (_loot.Count > 0 || _lootGold > 0 || _lootRations > 0)
            {
                // Show the booty window and only return to the map once it's dismissed. The
                // original blocks here (fcn.0004e124); raising it fire-and-forget and then
                // popping the combat scene (Complete) on the same tick tore the window down
                // before it could render — the loot was collectable in code but never shown.
                var items = _loot.Select(kvp => (kvp.Key, (ushort)Math.Min(ushort.MaxValue, kvp.Value))).ToList();
                int gold = _lootGold, rations = _lootRations;
                _ = WithFrozenClock(this, async x =>
                {
                    await x.RaiseA(new ShowBattleLootEvent(items, gold, rations));
                    x.ClearCombatScopedConditions();
                    x.Complete?.Invoke();
                });
                return;
            }
        }
        ClearCombatScopedConditions();
        Complete?.Invoke();
    }

    /// <summary>
    /// The five combat-scoped conditions are batch-cleared for every party member when a
    /// battle ends, regardless of outcome — RE'd from MAIN.EXE fcn.000650ad (called from
    /// both the battle-exit and victory paths). Everything else (Poisoned, Ill, Blind,
    /// Insane, Unconscious, ...) persists until an explicit cure.
    /// </summary>
    void ClearCombatScopedConditions()
    {
        ReadOnlySpan<UAlbion.Formats.Assets.Sheets.PlayerCondition> combatScoped =
        [
            UAlbion.Formats.Assets.Sheets.PlayerCondition.Irritated,
            UAlbion.Formats.Assets.Sheets.PlayerCondition.Asleep,
            UAlbion.Formats.Assets.Sheets.PlayerCondition.Panicking,
            UAlbion.Formats.Assets.Sheets.PlayerCondition.Fleeing,
            UAlbion.Formats.Assets.Sheets.PlayerCondition.Paralysed
        ];

        foreach (var p in _mobs)
        {
            if (p.SheetId.Type != AssetType.PartySheet)
                continue;
            var target = TryToTarget(p);
            if (target == null)
                continue;
            foreach (var condition in combatScoped)
                Raise(new ChangeStatusEvent(target.Value, condition, NumericOperation.SubtractAmount, 1));
        }
    }

    int TileOf(ICombatParticipant p) => p == null ? -1 : Array.IndexOf(_tiles, p);

    /// <summary>
    /// Order combatants descending by Speed (the original engine's initiative formula).
    /// Stable order within equal initiative — first party then monsters — for determinism in tests.
    /// </summary>
    static IEnumerable<(ICombatParticipant Attacker, bool IsParty)> OrderByInitiative(
        List<ICombatParticipant> party,
        List<ICombatParticipant> mobs)
        => InitiativeOrder.Order(party, mobs, EffectiveSpeed);

    static int EffectiveSpeed(ICombatParticipant p)
        => (p?.Effective?.Attributes?.Speed?.Current ?? 0)
           + (p != null ? CombatBuffs.Bonus(p, CombatBuffs.BuffKind.Speed) : 0);

    void DecaySleepOnAllCombatants()
    {
        foreach (var p in _mobs)
        {
            if (LifePoints(p) <= 0) continue;
            if ((Conditions(p) & UAlbion.Formats.Assets.Sheets.PlayerConditions.Asleep) == 0) continue;
            var target = TryToTarget(p);
            if (target != null)
            {
                Raise(new ChangeStatusEvent(target.Value, UAlbion.Formats.Assets.Sheets.PlayerCondition.Asleep, NumericOperation.SubtractAmount, 1));
            }
            else if (_liveConditions.TryGetValue(p, out var c)) // monster — wake via the shadow
            {
                _liveConditions[p] = c & ~UAlbion.Formats.Assets.Sheets.PlayerConditions.Asleep;
            }
        }
    }

    IEnumerable<ICombatParticipant> LiveParticipants(bool forParty)
    {
        foreach (var p in _mobs)
        {
            if (IsParty(p) != forParty) continue;
            if (LifePoints(p) <= 0) continue;
            if (_removed.Contains(p)) continue; // fled / removed from battle
            yield return p;
        }
    }

    static bool IsParty(ICombatParticipant p)
        => p.CombatPosition / SavedGame.CombatColumns >= SavedGame.CombatRowsForMobs;

    protected override void Subscribed()
    {
        if (_mobs.Count > 0)
            return;

        CombatBuffs.Clear(); // Buffs are battle-scoped

        foreach (var partyMember in Resolve<IParty>().StatusBarOrder)
        {
            _mobs.Add(partyMember);
            _tiles[partyMember.CombatPosition] = partyMember;
        }

        var group = Assets.LoadMonsterGroup(_groupId);
        if (group == null)
        {
            Error($"Tried to start battle with group {_groupId}, but no such group was found.");
            Enqueue(new EndCombatEvent(CombatResult.Victory));
            return;
        }

        for (int row = 0; row < SavedGame.CombatRowsForMobs; row++)
        {
            for (int column = 0; column < SavedGame.CombatColumns; column++)
            {
                var index = row * SavedGame.CombatColumns + column;
                MonsterId mobId = group.Grid[index];
                if (mobId.IsNone)
                    continue;

                // CombatPosition convention: mobs occupy the top CombatRowsForMobs rows
                // (positions 0..17 with 5x6 grid); party members occupy the bottom
                // CombatRowsForParty rows (positions 18..29) — see
                // GameState.GetCombatPositionForPlayer which adds CombatRowsForMobs*Columns
                // to translate the stored party-relative slot into the absolute grid.
                var monster = AttachChild(Resolve<IMonsterFactory>().BuildMonster(mobId, index));

                _mobs.Add(monster);
                _tiles[monster.CombatPosition] = monster;
            }
        }

        // Morale formula baseline (fcn.00051506 reads the round-start total 0x15f118).
        _initialMonsterCount = _mobs.Count(m => !IsParty(m));
    }

    public ICombatParticipant GetTile(int x, int y)
    {
        int tileIndex = x + y * SavedGame.CombatColumns;
        return GetTile(tileIndex);
    }

    public ICombatParticipant GetTile(int tileIndex)
        => tileIndex < 0 || tileIndex >= _tiles.Length ? null : _tiles[tileIndex];

    public int GetLifePoints(ICombatParticipant participant) => LifePoints(participant);

    /// <summary>Diagnostic accessor: live SP (monster casts deduct from the _liveSp shadow,
    /// not the frozen sheet — dumping Effective.Magic.SpellPoints.Current shows the
    /// pre-battle value forever).</summary>
    public int GetSpellPoints(ICombatParticipant participant) => SpellPoints(participant);

    /// <summary>Diagnostic accessor: merged conditions (monster debuffs live in the battle's
    /// condition shadow, not the sheet — dumping Effective.Combat.Conditions shows None for
    /// every monster no matter what landed on it).</summary>
    public UAlbion.Formats.Assets.Sheets.PlayerConditions GetConditions(ICombatParticipant participant) => Conditions(participant);
}
