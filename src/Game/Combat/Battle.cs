using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Combat;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

/// <summary>
/// Contains the logical state of a battle. The top-level combat UI is handled by <see cref="CombatDialog"/>.
///
/// The player gives his orders while nothing moves. Then a round is played: first all monsters, and the members of the
/// party who are out of control, decide what to do. After that everybody acts in the order of his speed. Two things
/// that nobody does have their place in this order as well: the traps, and the magical effects that wear off.
/// </summary>
public partial class Battle : GameComponent, IReadOnlyBattle
{
    const int TrapSpeed = 51;
    const int EffectSpeed = 0;

    readonly MonsterGroupId _groupId;
    readonly BattleView _view;
    readonly List<Combatant> _combatants = []; // The party first
    readonly List<ICombatParticipant> _participants = [];
    readonly Combatant[] _tiles = new Combatant[CombatGrid.Size];
    readonly CombatTrap[] _traps = new CombatTrap[CombatGrid.Size];

    int _monsterCount; // At the start
    bool _roundInProgress;
    bool _combatEnded;
    bool _surrendered;

    public IReadOnlyList<ICombatParticipant> Mobs => _participants;
    public event Action Complete;

    public Battle(MonsterGroupId groupId, SpriteId backgroundId)
    {
        // Handles EXTERNAL end_combat raises (debug menu, scripts). The battle itself calls HandleCombatEnd directly
        // because Raise() skips the sender's handlers.
        On<EndCombatEvent>(e => HandleCombatEnd(e.Result, false));
        OnAsync<BeginCombatRoundEvent>(BeginRoundAsync);
        OnAsync<ObserveCombatEvent>(Observe);
        On<QueueCombatActionEvent>(OnQueueAction);
        On<BeginCombatTargetPickEvent>(OnBeginPick);
        On<CombatTilePickedEvent>(e => OnTilePicked(e.TileIndex));
        On<CancelCombatPickEvent>(_ => EndPick());
        OnAsync<CombatAdvancePartyEvent>(_ => AdvanceParty());
        On<CombatDamageEvent>(OnCombatDamage);
        On<EngineUpdateEvent>(OnUpdate);

        _groupId = groupId;
        AttachChild(new CombatActionPicker());
        AttachChild(new CombatAudio());
        _view = AttachChild(new BattleView(this)); // the animated battle scene (backdrop + monster sprites)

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
        AttachChild(new Gui.Controls.UiFixedPositionElement(
            backgroundId,
            new Core.Rectangle(0, 0, 360, 192),
            BattleView.BackdropLayer,
            Core.Visual.SpriteKeyFlags.ZeroOpaque,
            goesOn: true));
    }

    IRandom Random => Resolve<IRandom>();

    /// <summary>The faults of the original are repaired. Only for comparisons with the original program they can be brought back.</summary>
    bool OriginalFaults => ReadVar(V.User.Debug.OriginalFaults);

    IEnumerable<Combatant> Present => _combatants.Where(x => !x.IsGone);
    IEnumerable<Combatant> Monsters => Present.Where(x => !x.IsParty);

    /// <summary>The members of the party who can still win this</summary>
    IEnumerable<Combatant> Fighters => Present.Where(x => x.IsParty && (Conditions(x) & CombatConditions.Lost) == 0);

    Combatant Find(ICombatParticipant participant) => _combatants.Find(x => ReferenceEquals(x.Participant, participant));

    protected override void Subscribed()
    {
        if (_combatants.Count > 0) // Coming back from another screen
            return;

        Raise(new DescriptionTextEvent(null)); // The last message of the previous fight
        foreach (var member in Resolve<IParty>().StatusBarOrder)
            if ((member.Effective.Combat.Conditions & PlayerConditions.Unconscious) == 0)
                Add(new Combatant(member, true, member.CombatPosition));

        var group = Assets.LoadMonsterGroup(_groupId);
        if (group == null)
        {
            Error($"Tried to start battle with group {_groupId}, but no such group was found.");
            Enqueue(new EndCombatEvent(CombatResult.Victory));
            return;
        }

        for (int tile = 0; tile < group.Grid.Length && tile < CombatGrid.Size; tile++)
        {
            MonsterId id = group.Grid[tile];
            if (id.IsNone)
                continue;

            var monster = AttachChild(Resolve<IMonsterFactory>().BuildMonster(id, tile));
            var abilities = MonsterAi.AvailableActions.Melee | MonsterAi.AvailableActions.Ranged;
            if ((monster.Effective.Magic?.SpellClasses ?? 0) != 0)
                abilities |= MonsterAi.AvailableActions.Magic;

            Add(new Combatant(monster, false, tile) { Abilities = abilities });
        }

        _monsterCount = Monsters.Count();
    }

    void Add(Combatant combatant)
    {
        _combatants.Add(combatant);
        _participants.Add(combatant.Participant);
        _tiles[combatant.Tile] = combatant;
    }

    AlbionTask Observe(ObserveCombatEvent _) =>
        WithFrozenClock(this, async x =>
        {
            Raise(new CombatDialog.ShowCombatDialogEvent(false));
            var dlg = x.AttachChild(new InvisibleWaitForClickDialog());
            await dlg.Task;
            Raise(new CombatDialog.ShowCombatDialogEvent(true));
        });

    // ------------------------------------------------------------------ the round

    async AlbionTask BeginRoundAsync(BeginCombatRoundEvent _)
    {
        // One round at a time, the player might be quicker than the animations
        if (_roundInProgress || _combatEnded)
            return;

        // The tactical map disappears, so that the player sees what happens
        EndPick();
        ForgetDamage();
        _roundInProgress = true;
        Raise(new CombatDialog.ShowCombatDialogEvent(false));
        try { await RunRound(); }
        finally { _roundInProgress = false; }
        if (!_combatEnded)
            Raise(new CombatDialog.ShowCombatDialogEvent(true));
    }

    async AlbionTask RunRound()
    {
        _hasAdvanced = false;
        await UpdateControl();
        if (_combatEnded || CheckBattleOver())
            return;

        foreach (var monster in Monsters.Where(x => !x.IsOutOfControl).ToList())
            DecideForMonster(monster);
        foreach (var combatant in Present.Where(x => x.IsOutOfControl).ToList())
            DecideWithoutControl(combatant);

        foreach (var (action, _) in BuildSequence())
        {
            await action();
            await Settle();
            await Talk();
            await AnnounceFallenMembers();
            if (_combatEnded)
                return;

            await UpdateControl();
            if (_combatEnded || CheckBattleOver())
                return;
        }

        await Pause(0.3f);
        CheckOrders();
        Raise(new DescriptionTextEvent(null));
    }

    List<(Func<AlbionTask> Action, int Speed)> BuildSequence()
    {
        // Those who are gone keep their place, otherwise it would be decided anew who of two equally fast ones is first
        var sequence = new List<(Func<AlbionTask> Action, int Speed)>();
        foreach (var combatant in _combatants)
            sequence.Add((() => TakeTurn(combatant), EffectiveSpeed(combatant)));

        sequence.Add((SpringTraps, TrapSpeed));
        sequence.Add((WearOffEffects, EffectSpeed));
        InitiativeOrder.Sort(sequence, x => x.Speed);
        return sequence;
    }

    async AlbionTask TakeTurn(Combatant combatant)
    {
        var action = combatant.Order.Action;
        if (combatant.IsGone || action == CombatAction.None)
            return;

        if ((Conditions(combatant) & CombatConditions.Forbidding(action)) != 0)
        {
            combatant.Order = CombatOrder.None;
            return;
        }

        TraceLog.Emit("combat_turn", ("actor", combatant.Participant.SheetId), ("from", combatant.Tile), ("action", action), ("target", combatant.Order.Target));
        switch (action)
        {
            case CombatAction.Move: await Walk(combatant); break;
            case CombatAction.Melee: await Attack(combatant, false); break;
            case CombatAction.Ranged: await Attack(combatant, true); break;
            case CombatAction.Retreat: await Flee(combatant); break;
            case CombatAction.CastSpell or CombatAction.UseItem: await PerformMagic(combatant); break;
        }
    }

    /// <summary>Whoever lost consciousness leaves the field, and whoever lost control forgets his orders.</summary>
    async AlbionTask UpdateControl()
    {
        foreach (var combatant in Present.ToList())
        {
            var conditions = Conditions(combatant);
            if ((conditions & PlayerConditions.Unconscious) != 0)
                Leave(combatant);
            else if ((conditions & CombatConditions.OutOfControl) == 0)
            {
                // In the original a member who was cured never listened to orders again
                if (!combatant.IsParty || !OriginalFaults)
                    combatant.IsOutOfControl = false;
            }
            else if (!combatant.IsOutOfControl)
            {
                combatant.IsOutOfControl = true;
                combatant.Order = CombatOrder.None;
            }
        }

        await RaiseA(new CheckLeaderEvent()); // The round goes on when there is a leader again
    }

    void Leave(Combatant combatant)
    {
        if (combatant.IsGone)
            return;

        _tiles[combatant.Tile] = null;
        combatant.Tile = -1;
        combatant.Order = CombatOrder.None;
        RemoveEffects(combatant);
    }

    bool CheckBattleOver()
    {
        CombatResult result;
        if (!Fighters.Any())
        {
            bool fled = _combatants.Any(x => x.IsParty && (Conditions(x) & PlayerConditions.Fleeing) != 0);
            result = fled ? CombatResult.Retreat : CombatResult.PartyKilled;
        }
        else if (!Monsters.Any())
            result = CombatResult.Victory;
        else if (_surrendered)
            result = CombatResult.Surrender;
        else
            return false;

        Raise(new EndCombatEvent(result));
        HandleCombatEnd(result, true);
        return true;
    }

    /// <summary>
    /// Called when a save is loaded / new game starts while a battle is live. No XP, loot or condition processing:
    /// the incoming game state supersedes the battle. Whoever waits for its end waits in vain.
    /// </summary>
    public void Abort() => _combatEnded = true;

    /// <param name="result">How it ends</param>
    /// <param name="isWon">False if somebody else ended it, e.g. a test</param>
    void HandleCombatEnd(CombatResult result, bool isWon)
    {
        if (_combatEnded) // Guard against double-handling (external raise + direct call)
            return;

        _combatEnded = true;
        EndPick();
        foreach (var x in _combatants)
            RemoveEffects(x);
        ClearCombatScopedConditions();
        if (result == CombatResult.Victory && (isWon || HasSpoils))
        {
            _ = WithFrozenClock(this, async x =>
            {
                await x.ShareSpoils();
                x.Complete?.Invoke();
            });
        }
        else
            Complete?.Invoke();
    }

    // ------------------------------------------------------------------ waiting

    // All waiting is done with the clock of the battle. It stands still while another screen is open, e.g. the main menu.
    float _time;
    readonly List<(Func<bool> IsDone, float Latest, AlbionTaskCore Task)> _waiting = [];

    void OnUpdate(EngineUpdateEvent e)
    {
        _time += e.DeltaSeconds;
        for (int i = 0; i < _waiting.Count;)
        {
            var (isDone, latest, task) = _waiting[i];
            if (_time < latest && !isDone())
            {
                i++;
                continue;
            }

            _waiting.RemoveAt(i);
            task.Complete();
        }
    }

    AlbionTask Until(Func<bool> isDone, float maxSeconds)
    {
        var task = new AlbionTaskCore("Battle.Until");
        _waiting.Add((isDone, _time + maxSeconds, task));
        return task.UntypedTask;
    }

    AlbionTask Pause(float seconds) => Until(static () => false, seconds);

    /// <summary>Wait until everything that moves in the battle view has come to an end.</summary>
    AlbionTask Settle() => _view.IsBusy ? Until(() => !_view.IsBusy, LongestAnimation) : AlbionTask.CompletedTask;
    const float LongestAnimation = 30; // Something must have gone wrong then

    // ------------------------------------------------------------------ what others may see

    public bool IsRoundInProgress => _roundInProgress;
    public ICombatParticipant GetTile(int x, int y) => GetTile(x + y * CombatGrid.Columns);
    public ICombatParticipant GetTile(int tileIndex) => tileIndex is < 0 or >= CombatGrid.Size ? null : _tiles[tileIndex]?.Participant;
    public int GetLifePoints(ICombatParticipant participant) => participant?.Effective?.Combat?.LifePoints?.Current ?? 0;
    public int GetSpellPoints(ICombatParticipant participant) => participant?.Effective?.Magic?.SpellPoints?.Current ?? 0;
    public PlayerConditions GetConditions(ICombatParticipant participant) => Find(participant) is { } x ? Conditions(x) : 0;
    public CombatOrder GetOrder(ICombatParticipant participant) => Find(participant)?.Order ?? CombatOrder.None;
    public int GetLastDamage(ICombatParticipant participant) => Find(participant)?.LastDamage ?? 0;
    public bool HasTrap(int tileIndex) => tileIndex is >= 0 and < CombatGrid.Size && _traps[tileIndex] != null;
    public int GetRoundsLeft(ICombatParticipant participant, CombatEffect effect) => Find(participant)?.Effects.GetValueOrDefault(effect) ?? 0;
}
