using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game.State;

public class GameState : GameServiceComponent<IGameState>, IGameState
{
    const int DaysPerMonth = 30;
    const int HoursPerDay = 24;

    readonly SheetApplier _sheetApplier;
    readonly StatusConditionTicker _ticker;
    SavedGame _game;
    Party _party;
    CharacterSheet _leader;
    CharacterSheet _subject;
    CharacterSheet _currentInventory;
    CharacterSheet _combatant;
    CharacterSheet _victim;
    ItemData _weapon;

    public ICharacterSheet Leader    => _leader;
    public ICharacterSheet Subject   => _subject;
    public ICharacterSheet CurrentInventory => _currentInventory;
    public ICharacterSheet Combatant => _combatant;
    public ICharacterSheet Victim    => _victim;
    public ItemData Weapon => _weapon;

    public DateTime Time => SavedGame.Epoch + (_game?.ElapsedTime ?? TimeSpan.Zero);
    public int HoursSinceResting => _game?.HoursSinceResting ?? 0;

    const int PauseAfterFlight = 4;
    long _pauseEnd; // In steps
    long Step => Time.Ticks / (GameTime.SecondsPerStep * TimeSpan.TicksPerSecond);
    public int MonsterPause => (int)Math.Clamp(_pauseEnd - Step, 0, PauseAfterFlight); // Scripts can also turn the clock back
    public bool IsWaiting => _isSkippingTime;
    public IParty Party => _party;
    // Null-safe pre-load: UI events (portrait menus etc.) can fire before any game is loaded.
    public ICharacterSheet GetSheet(SheetId id) => _game != null && _game.Sheets.TryGetValue(id, out var sheet) ? sheet : null;
    public short GetTicker(TickerId id) => _game.Tickers.TryGetValue(id, out var value) ? value : (short)0;
    public bool GetSwitch(SwitchId id) => _game.GetSwitch(id);
    public IPlayer GetPlayerForCombatPosition(int position) => 
        _party.StatusBarOrder
            .Where((_, i) => _game.CombatPositions[i] == position)
            .FirstOrDefault();

    public int? GetCombatPositionForPlayer(PartyMemberId id)
    {
        var offset = (SavedGame.CombatRows - SavedGame.CombatRowsForParty) * SavedGame.CombatColumns;
        for (int i = 0; i < _party.StatusBarOrder.Count; i++)
            if (_party.StatusBarOrder[i].Id == id)
                return _game.CombatPositions[i] + offset;

        return null;
    }

    public MapChangeCollection TemporaryMapChanges => _game.TemporaryMapChanges;
    public MapChangeCollection PermanentMapChanges => _game.PermanentMapChanges;
    public ActiveItems ActiveItems => _game.ActiveItems;
    public IList<NpcState> Npcs => _game.Npcs;
    public IDictionary<AutomapId, byte[]> Automaps => _game.Automaps;
    public bool IsChainDisabled(MapId mapId, ushort chain) => _game.IsChainDisabled(mapId, chain);
    public bool IsNpcDisabled(MapId mapId, byte npcNum) => _game.IsNpcDisabled(mapId, npcNum);
    public bool IsChestOpen(ChestId id) => _game?.IsChestOpen(id) ?? false;
    public bool IsDoorOpen(DoorId id) => _game?.IsDoorOpen(id) ?? false;

    // Conversation keywords discovered by the party, shared across every NPC so a word learnt
    // from one carries to the next. Runtime store (carries within a session); cross-save
    // persistence pends the decoded save-format word offset.
    readonly HashSet<WordId> _discoveredWords = [];
    public IReadOnlyCollection<WordId> DiscoveredWords => _discoveredWords;
    public void DiscoverWord(WordId word) { if (!word.IsNone) _discoveredWords.Add(word); }
    public bool IsAutomapMarkerFound(int markerId) => _game?.IsAutomapMarkerFound(markerId) ?? false;
    public void SetAutomapMarkerFound(int markerId) => _game?.SetAutomapMarkerFound(markerId, true);

    public int GetActiveSpellPct(PartyMemberId member, int type)
        => _game?.GetActiveSpellPct(member.Id, type) ?? 0;

    public int GetActiveSpellHours(PartyMemberId member, int type)
        => _game?.GetActiveSpellHours(member.Id, type) ?? 0;

    public int AmbientLightSpellPct => _game?.GetAmbientLightPct() ?? 0;
    public bool IsEventUsed(VisitedEvent visited) => _game.IsEventUsed(visited);

    public MapId MapId => _game.MapId;
    public MapLightingMode MapLight => _game?.Light ?? MapLightingMode.AlwaysLight;
    public MapId MapIdForNpcs
    {
        get => _game.MapIdForNpcs;
        set => _game.MapIdForNpcs = value;
    }

    readonly MapSounds _sounds;

    public GameState()
    {
        OnAsync<NewGameEvent>(e => NewGame(e.MapId, e.X, e.Y));
        OnAsync<SyntheticScenarioEvent>(e => BuildSyntheticScenario(e.Name));
        OnAsync<LoadGameEvent>(e => LoadGame(e.Id));
        On<GameOverEvent>(_ => _isOver = true);
        On<StoryEndedEvent>(_ => _isOver = true);
        OnAsync<SaveGameEvent>(e => SaveGame(e.Id, e.Name, e.IsAutomatic));
        On<FastClockEvent>(e => TickCount += e.Frames);
        On<MonstersPauseEvent>(_ => _pauseEnd = Step + PauseAfterFlight);
        On<GetTimeEvent>(_ => Info(Time.ToString("O")));
        On<SetTimeEvent>(e => _game.ElapsedTime = e.Time - SavedGame.Epoch);
        On<EventVisitedEvent>(e => _game?.UseEvent(e.Visited));
        On<LoadMapEvent>(OnLoadMap);
        On<MapLightingEvent>(OnMapLighting);
        On<SwitchEvent>(OnSwitch);
        On<ClearQuestBitEvent>(e => _game.SetSwitch(e.QuestId, false));
        On<TickerEvent>(OnTicker);
        // word_known map event: mark a keyword discovered so it carries to other NPCs.
        On<WordKnownEvent>(e =>
        {
            // TXT-03: honour the SwitchOperation — Clear removes, Set adds, Toggle flips. The old
            // form treated Set AND Toggle as "add" and Clear as a no-op, so a word could never be
            // un-known.
            if (e.Word.IsNone) return;
            switch (e.Operation)
            {
                case SwitchOperation.Clear: _discoveredWords.Remove(e.Word); break;
                case SwitchOperation.Set: _discoveredWords.Add(e.Word); break;
                case SwitchOperation.Toggle:
                    if (!_discoveredWords.Remove(e.Word)) _discoveredWords.Add(e.Word);
                    break;
            }
        });
        OnAsync<ModifyDaysEvent>(OnModifyDays);
        OnAsync<ModifyHoursEvent>(OnModifyHours);
        On<ModifyMTicksEvent>(OnModifyMTicks);
        OnAsync<TrapEvent>(OnTrap);
        // In 1/60 s, 0 = until the player clicks or presses a key (Pause_event)
        OnAsync<PauseEvent>(e => e.Length == 0 ? RaiseA(new WaitForClickEvent()) : RaiseA(new WallClockTimerEvent(e.Length / 60.0f)));
        // clone_automap (0x10): copy one map's automap discovery bytes onto another — used
        // when a map has pre/post-event variants so exploration carries across the swap.
        On<CloneAutomapEvent>(e =>
        {
            if (_game == null || e.From.IsNone || e.To.IsNone)
                return;
            if (_game.Automaps.TryGetValue(new AutomapId(e.From.Id), out var bytes) && bytes != null)
                _game.Automaps[new AutomapId(e.To.Id)] = (byte[])bytes.Clone();
            else
                Info($"[CloneAutomap] no discovery data for {e.From}, nothing to copy to {e.To}");

            // What has been changed for good, and the points one can travel to. The original also copies who is absent and which chains
            // are off, but from and to the wrong maps, see MapFlagRepair. So nothing of that has ever been seen, and we leave it.
            // It also copies the first events of changed chains as they are, but on the other map they have other numbers.
            var (before, afterwards) = (Assets.LoadMap(e.From) as BaseMapData, Assets.LoadMap(e.To) as BaseMapData);
            foreach (var change in _game.PermanentMapChanges.Where(x => x.MapId == e.From).ToList())
            {
                var value = change.ChangeType == IconChangeType.Chain && before != null && afterwards != null && !ReadVar(V.User.Debug.OriginalFaults)
                    ? ChainChangeRepair.GetSameChain(before, afterwards, change.Value)
                    : change.Value;
                _game.PermanentMapChanges.Update(e.To, change.X, change.Y, change.ChangeType, change.Layers, value);
            }

            if (Assets.LoadMap(e.From) is MapData3D from && Assets.LoadMap(e.To) is MapData3D to)
                foreach (var point in from.Automap)
                    if (to.Automap.Find(p => p.X == point.X && p.Y == point.Y) is { } same)
                        _game.SetAutomapMarkerFound(same.MarkerId, _game.IsAutomapMarkerFound(point.MarkerId));
        });
        OnAsync<PartyWaitEvent>(OnWait);
        OnAsync<RestEvent>(OnRest);
        OnAsync<SleepAtInnEvent>(e => MakeCamp(0, e.Percent));
        On<HourElapsedEvent>(_ => ProcessHourElapsed());
        On<SetCombatLootEvent>(e => _loot = e.Loot);
        On<HealEvent>(Heal);
        On<RecuperateEvent>(e => Recuperate(e.MemberId, e.Percent));
        On<ResetFatigueEvent>(_ => { if (_game != null) _game.HoursSinceResting = 0; }); // Recuperation = magical full rest
        On<AddActiveSpellEvent>(e =>
        {
            // Write-once while empty (fcn.000607da) — re-casts on an active entry do nothing.
            _game?.TryAddActiveSpell(e.MemberId.Id, e.EntryType, e.Hours, e.Percent);
        });
        On<AddAmbientLightSpellEvent>(e =>
        {
            // The Light spell's ambient entry ACCUMULATES (fcn.0006085d).
            _game?.AddAmbientLight(e.Hours, e.Percent);
            Raise(new DungeonLightChangedEvent());
        });
        On<SetSpecialItemActiveEvent>(ActivateItem);
        On<EventChainOffEvent>(e => _game.SetChainDisabled(e.Map, e.ChainNumber, SetFlag(e.Operation, _game.IsChainDisabled(e.Map, e.ChainNumber))));
        On<ModifyNpcOffEvent>(e => _game.SetNpcDisabled(e.Map, e.NpcNum, SetFlag(e.Operation, _game.IsNpcDisabled(e.Map, e.NpcNum))));
        On<NpcOffEvent>(e => _game.SetNpcDisabled(MapId.None, e.NpcNum, true));
        On<NpcOnEvent>(e => _game.SetNpcDisabled(MapId.None, e.NpcNum, false));
        On<SetChestOpenEvent>(e => _game.SetChestOpen(e.Chest, SetFlag(e.Operation, _game.IsChestOpen(e.Chest))));
        On<SetDoorOpenEvent>(e => _game.SetDoorOpen(e.Door, SetFlag(e.Operation, _game.IsDoorOpen(e.Door))));
        // The data-change family is a set of sibling classes (one per ChangeProperty kind),
        // not subclasses of DataChangeEvent — each needs its own subscription or script
        // events like change_status / change_attribute silently do nothing.
        OnAsync<DataChangeEvent>(e =>
        {
            OnDataChange(e);
            return e.ChangeProperty == ChangeProperty.Experience ? CheckLevels() : AlbionTask.CompletedTask;
        });
        On<PayWithLifeEvent>(e => OnDataChange(new DataChangeEvent(e.MemberId, ChangeProperty.Health, NumericOperation.SubtractAmount, e.Amount), true));
        On<ChangeStatusEvent>(OnDataChange);
        OnAsync<ChangeItemEvent>(e =>
        {
            OnDataChange(ReadVar(V.User.Debug.OriginalFaults) ? e : OriginalEventFaults.Correct(e));
            return Resolve<IGiftManager>().Tell();
        });
        On<ChangeAttributeEvent>(OnDataChange);
        On<ChangeSkillEvent>(OnDataChange);
        On<ChangeLanguageEvent>(OnDataChange);
        On<ChangeEventSetEvent>(OnDataChange);
        On<ChangeWordSetEvent>(OnDataChange);
        On<ChangeSpellsEvent>(OnDataChange);
        On<SetContextEvent>(OnSetContext);

        AttachChild(new InventoryManager(GetWriteableInventory, GetItem));
        AttachChild(new GiftManager(GetWriteableInventory, GetItem));
        _sheetApplier = AttachChild(new SheetApplier());
        _ticker = AttachChild(new StatusConditionTicker(() => GrowsTired));
        AttachChild(new LeaderSelector());
        _sounds = AttachChild(new MapSounds());
    }

    void OnLoadMap(LoadMapEvent e)
    {
        if (_game == null)
            return;

        SetMap(e.MapId);
        _pauseEnd = 0; // The monsters of another map know nothing of it
    }

    void SetMap(MapId mapId)
    {
        _game.MapId = mapId;
        _game.Light = Assets.LoadMap(mapId)?.LightingMode ?? MapLightingMode.AlwaysLight;
    }

    // Stays in force until the party leaves the map
    void OnMapLighting(MapLightingEvent e)
    {
        _game.Light = (MapLightingMode)e.LightLevel;
        Raise(new DungeonLightChangedEvent());
    }

    void OnSwitch(SwitchEvent e)
    {
        _game.SetSwitch(e.SwitchId, e.Operation switch
        {
            SwitchOperation.Clear => false,
            SwitchOperation.Set => true,
            SwitchOperation.Toggle => !_game.GetSwitch(e.SwitchId),
            _ => false
        });
    }

    void OnTicker(TickerEvent e)
    {
        _game.Tickers.TryGetValue(e.TickerId, out var curValue);
        _game.Tickers[e.TickerId] = (byte)e.Operation.Apply(curValue, e.Amount, 0, 255);
    }

    /// <summary>
    /// The members of the party that a trap is aimed at, before looking at their gender and state.
    /// </summary>
    internal static IEnumerable<PartyMemberId> GetTrapTargets(TrapEvent e, IEnumerable<PartyMemberId> party, PartyMemberId leader) =>
        e.Target switch
        {
            TrapTarget.Leader => leader.IsNone ? [] : [leader],
            TrapTarget.Party => party,
            TrapTarget.Member => party.Where(x => x.Id == e.MemberNumber), // Not the place in the status bar
            _ => []
        };

    /// <summary>
    /// The only trap of the game that isn't one: in a scene in the fourth part of the Drinno somebody is struck down by it, and what is said afterwards is about that
    /// </summary>
    internal static bool IsScene(MapId map, TrapEvent e) => map == Base.Map.Drinno4 && e is { Target: TrapTarget.Member, MemberNumber: 3, Damage: 1000 };

    // Everyone the trap is meant for tries his luck, those who fail get the condition and the damage.
    // The result for the following events is whether the trap found a victim at all, lucky or not.
    async AlbionTask OnTrap(TrapEvent e)
    {
        var context = Context as EventContext;
        if (context != null)
            context.LastEventResult = false;

        if (_party == null)
            return;

        var rng = Resolve<IRandom>();
        bool isMeant = IsScene(_game.MapId, e);
        var ids = _party.StatusBarOrder.Select(x => x.Id).ToList();
        foreach (var id in GetTrapTargets(e, ids, _party.Leader.Id).ToList())
        {
            var member = _party[id];
            var sheet = GetSheet(id.ToSheet());
            if (member == null || sheet == null)
                continue;

            if ((e.GenderMask & (1 << (int)sheet.Gender)) == 0)
                continue;

            if ((sheet.Combat.Conditions & PlayerConditions.Unconscious) != 0)
                continue;

            if (context != null)
                context.LastEventResult = true;

            int luck = member.Effective.Attributes?.Luck?.Current ?? 0;
            if (UAlbion.Game.Combat.DamageCalculator.PercentRoll(luck, rng.Generate(100)))
            {
                OnSetContext(new SetContextEvent(ContextType.Subject, id));
                await RaiseA(new ShowMessageEvent(Base.SystemText.Misc_XWasLuckyAndEscapedTheTrap));
                continue;
            }

            // Note: Raise doesn't reach our own handlers, so these have to be called directly
            var target = (TargetId)id;
            if (e.Condition <= (byte)PlayerCondition.Irritated)
                OnDataChange(new ChangeStatusEvent(target, (PlayerCondition)e.Condition, NumericOperation.SetToMaximum), isMeant);

            if (e.Damage > 0)
            {
                int damage = UAlbion.Game.Combat.DamageCalculator.VaryDamage(e.Damage, rng.Generate(51));
                if (damage > 0)
                    OnDataChange(new DataChangeEvent(target, ChangeProperty.Health, NumericOperation.SubtractAmount, (ushort)Math.Min(ushort.MaxValue, damage)), isMeant);
            }

            // Changing the data clears the result
            if (context != null)
                context.LastEventResult = true;
        }
    }

    // Whoever changes the time makes everybody forget how tired he was
    void ForgetTiredness() => _game.HoursSinceResting = 0;

    async AlbionTask OnModifyDays(ModifyDaysEvent e) // Only SetAmount + AddAmount
    {
        ForgetTiredness();
        switch (e.Operation)
        {
            case NumericOperation.SetAmount:
            {
                var time = _game.ElapsedTime;
                var dayOfMonth = e.Amount % DaysPerMonth;
                int month = time.Days / DaysPerMonth;
                int newDays = month * DaysPerMonth + dayOfMonth;
                _game.ElapsedTime = new TimeSpan(newDays, time.Hours, time.Minutes, time.Seconds, time.Milliseconds);
                break;
            }
            case NumericOperation.AddAmount:
                // Was `for (i < Amount) AdvanceTimeInHours(Amount * HoursPerDay)` — advanced
                // Amount² days instead of Amount.
                await AdvanceTimeInHours(e.Amount * HoursPerDay);
                break;
        }
    }

    async AlbionTask OnModifyHours(ModifyHoursEvent e) // Only SetAmount + AddAmount
    {
        ForgetTiredness();
        switch (e.Operation)
        {
            case NumericOperation.SetAmount:
            {
                var time = _game.ElapsedTime;
                _game.ElapsedTime = new TimeSpan(time.Days, e.Amount % HoursPerDay, time.Minutes, time.Seconds);
                break;
            }
            case NumericOperation.AddAmount:
                // AdvanceTimeInHours already adds the hours — the extra ElapsedTime add here
                // doubled every time advance (rest for 8h moved the clock 16h).
                await AdvanceTimeInHours(e.Amount);
                break;
        }
    }

    void OnModifyMTicks(ModifyMTicksEvent e) // Only SetAmount + AddAmount
    {
        ForgetTiredness();
        switch (e.Operation)
        {
            case NumericOperation.SetAmount:
            {
                var time = _game.ElapsedTime;
                var minutes = e.Amount * 60.0f / 48;
                _game.ElapsedTime = new TimeSpan(time.Days, time.Hours, 0, 0) + TimeSpan.FromMinutes(minutes);
                break;
            }
            case NumericOperation.AddAmount:
            {
                var minutes = e.Amount * 60.0f / 48;
                _game.ElapsedTime += TimeSpan.FromMinutes(minutes);
                // AdvanceTimeInTicks(e.Amount);
                break;
            }
        }
    }

    void OnSetContext(SetContextEvent e)
    {
        var state = Resolve<IGameState>();

        var asset = e.AssetId.Type switch
        {
            AssetType.PartyMember => (object)state.GetSheet(((PartyMemberId)e.AssetId).ToSheet()),
            AssetType.PartySheet => state.GetSheet(e.AssetId),
            AssetType.NpcSheet => state.GetSheet(e.AssetId),
            AssetType.MonsterSheet => Assets.LoadSheet(e.AssetId),
            AssetType.Item => Assets.LoadItem(e.AssetId),
            _ => null
        };

        switch (e.Type)
        {
            case ContextType.Leader:
                _leader = (CharacterSheet)asset;
                break;
            case ContextType.Subject:
                _subject = (CharacterSheet)asset;
                break;
            case ContextType.Inventory:
                _currentInventory = (CharacterSheet)asset;
                break;
            case ContextType.Combatant:
                _combatant = (CharacterSheet)asset;
                break;
            case ContextType.Victim:
                _victim = (CharacterSheet)asset;
                break;
            case ContextType.Weapon:
                _weapon = (ItemData)asset;
                break;
        }
    }

    bool _isSkippingTime;

    /// <summary>Nobody gets tired while he sleeps or waits, nor in the spaceship.</summary>
    bool GrowsTired => !_isSkippingTime && ((TryResolve<IMapManager>()?.Current?.MapData as BaseMapData)?.Flags & MapFlags.TorontoAutomap) is not > 0;

    async AlbionTask AdvanceTimeInHours(int hours)
    {
        var game = _game;
        var map = MapId;
        _isSkippingTime = true;
        // The original advances bulk time (rest, wait, inn stays) through the normal
        // hour tick (fcn.000439b3), so the per-hour processing — EveryHour map event
        // chains, the poison drain, the fatigue counter, dungeon light decay — runs for
        // every hour skipped. GameClock only detects hour crossings from incremental
        // frame time, so we fire the events here. (No double-fire: GameClock re-reads
        // state.Time each frame, so it never sees the jump as a crossing.)
        // What an hour brings is over before the next one begins. If it leads the party to another map,
        // e.g. to the feast in the town hall, then nobody waits or sleeps any longer.
        for (int i = 0; i < hours && _game == game && MapId == map && !_isOver; i++)
        {
            var before = Time;
            _game.ElapsedTime += TimeSpan.FromHours(1);
            ProcessHourElapsed(); // RaiseA skips the handlers of the sender
            await RaiseA(HourElapsedEvent.Instance);
            if (_game == game && Time.Date != before.Date)
                await RaiseA(DayElapsedEvent.Instance);
        }

        if (_game == game) // Otherwise somebody has loaded another game meanwhile, and it may be waiting as well
            _isSkippingTime = false;
    }

    void ProcessHourElapsed()
    {
        if (_game == null) return;
        BurnTorches();
        _game.TickActiveSpells();
        if (GrowsTired && _game.HoursSinceResting < ushort.MaxValue)
            _game.HoursSinceResting++;
        _ticker.OnHour();
    }

    // Torch burn (RE docs/re/RE_MISC7.md §D, fcn.00049584): once per hour, decrement the charge byte
    // of every equipped AND backpack LightSource (type 0x16) on all members; 0xFF = infinite
    // (skip); when a torch reaches 0 it is destroyed. Recompute dungeon light after.
    void BurnTorches()
    {
        var assets = TryResolve<UAlbion.Formats.IAssetManager>();
        if (assets == null) return;

        bool anyBurnt = false;
        foreach (var member in _party.StatusBarOrder)
        {
            var sheet = member == null ? null : GetSheet(member.Id.ToSheet()) as CharacterSheet;
            var inv = sheet?.Inventory;
            if (inv == null) continue;

            bool memberChanged = false;
            foreach (var slot in inv.EnumerateAll())
            {
                if (slot == null || slot.Item.Type != AssetType.Item)
                    continue;
                var item = assets.LoadItem(slot.Item);
                if (item?.TypeId != ItemType.LightSource)
                    continue;
                // 0xFF = eternal flame (RE quirk: never depletes). 0 = an unlit/untracked torch
                // (a pre-fix save may still carry one) — leave it, don't destroy it.
                if (slot.Charges is 0 or 0xFF)
                    continue;

                slot.Charges--;
                anyBurnt = true;
                memberChanged = true;
                if (slot.Charges == 0)
                {
                    Info($"[Torch] {slot.Item} burnt out for {member.Id}");
                    slot.Clear();
                }
            }

            // The UI / Effective sheets / harness dumps rebuild on InventoryChangedEvent —
            // without it a burnt-out torch kept showing in the inventory indefinitely.
            if (memberChanged)
                Raise(new UAlbion.Game.Events.Inventory.InventoryChangedEvent(new UAlbion.Formats.Assets.Inv.InventoryId(member.Id)));
        }

        if (anyBurnt)
            Raise(new DungeonLightChangedEvent());
    }

    static bool SetFlag(SwitchOperation operation, bool value) =>
        operation switch
        {
            SwitchOperation.Clear => false,
            SwitchOperation.Set => true,
            SwitchOperation.Toggle => !value,
            _ => value
        };

    CharacterSheet GetTarget(TargetId id)
    {
        switch (id.Type)
        {
            // PartyMember ids must be remapped to PartySheet — Sheets is keyed by SheetId
            // and constructing a SheetId from a PartyMember-typed AssetId throws.
            case AssetType.PartyMember:
                return _game.Sheets.TryGetValue(new PartyMemberId(id.Id).ToSheet(), out var member) ? member : null;

            case AssetType.NpcSheet:
                return _game.Sheets.TryGetValue((AssetId)id, out var target) ? target : null;

            case AssetType.Target:
            {
                if (id == Base.Target.Leader) return _leader;
                if (id == Base.Target.Inventory) return _currentInventory;
                if (id == Base.Target.Attacker) return _combatant;
                if (id == Base.Target.Target) return _victim;
                if (id == Base.Target.Subject) return _subject;
                return null;

            }
            default: return null;
        }
    }

    void OnDataChange(IDataChangeEvent e) => OnDataChange(e, false);

    /// <param name="e">What happens to whom</param>
    /// <param name="isMeant">Also with god mode: a price, or a scene that needs it</param>
    void OnDataChange(IDataChangeEvent e, bool isMeant)
    {
        if (e.Target == Base.Target.Everyone)
        {
            foreach (var member in _party.StatusBarOrder.Select(x => _game.Sheets[x.Id.ToSheet()]).ToList())
                Apply(e, member, null, isMeant);
            return;
        }

        var target = GetTarget(e.Target);
        if (target == null)
        {
            Warn($"Could not resolve target {e.Target} when executing \"{e}\"");
            if (Context is EventContext context)
                context.LastEventResult = false;
            return;
        }

        Apply(e, target, null, isMeant);
    }

    // Everything that happens to somebody of the party can be seen: the points in a number on his portrait, a new condition
    // as a text. The only place where anybody of the party loses life or gets a condition, in fights as well: so god mode is decided here
    void Apply(IDataChangeEvent e, CharacterSheet sheet, int? number = null, bool isMeant = false)
    {
        int life = sheet.Combat.LifePoints.Current;
        var conditions = sheet.Combat.Conditions;
        var member = _party?.StatusBarOrder.FirstOrDefault(x => x.Id.ToSheet() == sheet.Id);
        _sheetApplier.Apply(e, sheet, member != null && !isMeant && ReadVar(V.User.Debug.GodMode));

        if (member == null)
            return;

        bool hasFallenOrRisen = ((conditions ^ sheet.Combat.Conditions) & PlayerConditions.Unconscious) != 0;
        int change = number ?? sheet.Combat.LifePoints.Current - life;
        if (change != 0 && !hasFallenOrRisen)
            Raise(new LifePointsChangedEvent(member.Id, change));

        var news = sheet.Combat.Conditions & ~conditions;
        if (news == 0 || TryResolve<ICombatManager>()?.IsFighting == true) // A fight tells everything itself
            return;

        OnSetContext(new SetContextEvent(ContextType.Subject, member.Id));
        foreach (var condition in Enum.GetValues<PlayerCondition>().Where(x => (news & x.ToFlag()) != 0))
            Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format((Base.SystemText)((int)Base.SystemText.Condition_XIsUnconscious + (int)condition))));
    }

    /// <summary>As soon as anybody gets experience everybody is looked at. Whoever is unconscious has to wait for the next time.</summary>
    async AlbionTask CheckLevels()
    {
        var tf = Resolve<ITextFormatter>();
        foreach (var member in _party.StatusBarOrder.Where(x => (x.Effective.Combat.Conditions & PlayerConditions.Unconscious) == 0).ToList())
        {
            if (!_game.Sheets.TryGetValue(member.Id.ToSheet(), out var sheet) || SheetApplier.TryRaiseLevel(sheet, member.Effective.Attributes.Intelligence.Current) is not { } training)
                continue;

            Raise(new InventoryChangedEvent(new InventoryId(sheet.Id)));
            Raise(new SheetChangedEvent(sheet.Id));
            Info($"{sheet.Id} is on level {sheet.Level} now");

            var name = Assets.LoadCharacterName(sheet);
            var (life, attacks) = (sheet.Combat.LifePoints.Max, sheet.Combat.ActionPoints);
            await Tell(sheet.Magic.SpellClasses != 0
                ? tf.Format(Base.SystemText.Misc_XHasReachedLevelNLifePointsNSpellPointsNAdditionalTrainingPointsNAttacksPerRoundN, name, sheet.Level, life, sheet.Magic.SpellPoints.Max, training, attacks)
                : tf.Format(Base.SystemText.Misc_XHasReachedLevelNLifePointsNAdditionalTrainingPointsNAttacksPerRoundN, name, sheet.Level, life, training, attacks));

            if (SheetApplier.IsAtTheTop(sheet))
                await Tell(tf.Format(Base.SystemText.Misc_XHasReachedTheMaximumCharacterLevel, name));
        }
    }

    AlbionTask Tell(IText text) => WithFrozenClock(this, x => x.RaiseA(new ShowMessageEvent(text)));

    void Heal(HealEvent e)
    {
        if (e.Amount == 0 || !_game.Sheets.TryGetValue(e.MemberId.ToSheet(), out var sheet))
            return;

        // This wakes also somebody who has all of his life. No number is shown then
        bool wasDown = (sheet.Combat.Conditions & PlayerConditions.Unconscious) != 0;
        Apply(new DataChangeEvent(e.MemberId, ChangeProperty.Health, NumericOperation.AddAmount, e.Amount), sheet, wasDown ? 0 : e.Amount);
        if (wasDown)
            Apply(new ChangeStatusEvent(e.MemberId, PlayerCondition.Unconscious, NumericOperation.SetToMinimum), sheet);
    }


    public IInventory GetInventory(InventoryId id)
    {
        if (id.Type == InventoryType.Player)
        {
            var player = _party[id.ToAssetId()];
            if (player != null)
                return player.Apparent.Inventory;
        }

        return GetWriteableInventory(id);
    }

    Inventory GetWriteableInventory(InventoryId id)
    {
        Inventory inventory;
        switch(id.Type)
        {
            case InventoryType.Player:
                inventory = _game.Sheets.TryGetValue(id.ToSheetId(), out var member) ? member.Inventory : null;
                break;
            case InventoryType.Chest: _game.Inventories.TryGetValue(id.ToAssetId(), out inventory); break;
            case InventoryType.Merchant: _game.Inventories.TryGetValue(id.ToAssetId(), out inventory); break;
            case InventoryType.CombatLoot: return _loot;
            default:
                throw new InvalidOperationException($"Unexpected inventory type requested: \"{id.Type}\"");
        }

        return inventory;
    }

    ItemData GetItem(ItemId id) => Assets.LoadItemStrict(id);

    public int TickCount { get; private set; }
    public bool Loaded => _game != null && !_isOver;
    bool _isOver; // The party was defeated

    public int Session { get; private set; }
    Inventory _loot;
    void EndSession()
    {
        _loot = null;
        Session++;
        _isSkippingTime = false; // Whoever was waiting never finishes it
        Raise(new SessionEndingEvent());
    }

    public bool CanSave =>
        Loaded
        && TryResolve<ICombatManager>()?.IsFighting != true
        && TryResolve<IEventManager>() is not { Contexts.Count: > 0 };

    AlbionTask NewGame(MapId mapId, ushort x, ushort y)
    {
        EndSession();
        Raise(new ReloadAssetsEvent { KeepsPictures = true }); // Make sure we don't end up with cached assets from the last game.
        _game = new SavedGame
        {
            MapId = mapId,
            ElapsedTime = TimeSpan.FromHours(8), // Game starts at 8:00 AM
            PartyX = x,
            PartyY = y,
            PartyDirection = Direction.East,
            ActiveMembers = { [0] = Base.PartyMember.Tom },
            CombatPositions = { [0] = 1 } // Tom starts off in the second position
        };
        SetMap(mapId);

        LoadAllSheetsAndInventories(_game);
        return InitialiseGame();
    }

    // Load every party/NPC sheet and chest/merchant inventory into the save (shared by NewGame
    // and synthetic-scenario construction). The full sheet set is always present; ActiveMembers
    // just selects which become the live party.
    void LoadAllSheetsAndInventories(SavedGame game)
    {
        var assets = Assets;
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.PartySheet))
            game.Sheets.Add(id, assets.LoadSheet(id));

        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.NpcSheet))
            game.Sheets.Add(id, assets.LoadSheet(id));

        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Chest))
            game.Inventories.Add(id, assets.LoadInventory(id));

        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Merchant))
            game.Inventories.Add(id, assets.LoadInventory(id));
    }

    // Build an arbitrary game state from a SyntheticScenario (a parameterised NewGame) — the
    // save-independent "warp anywhere" path. Reuses InitialiseGame (the same path load_game uses),
    // so any map (2D/3D) loads cleanly; the only crash vector is the spawn tile, handled by the
    // post-init re-validation against the live collider.
    AlbionTask BuildSyntheticScenario(string name)
    {
        if (!SyntheticScenarioLibrary.TryGet(name, out var spec))
        {
            Error($"[synth] unknown scenario '{name}'");
            return AlbionTask.CompletedTask;
        }
        return BuildSyntheticScenarioCore(spec);
    }

    async AlbionTask BuildSyntheticScenarioCore(SyntheticScenario spec)
    {
        EndSession();
        Raise(new ReloadAssetsEvent { KeepsPictures = true });
        _game = new SavedGame
        {
            MapId = spec.Map,
            ElapsedTime = TimeSpan.FromHours(spec.TimeHours),
            PartyDirection = spec.Direction,
            PartyX = spec.X ?? 1,
            PartyY = spec.Y ?? 1,
        };
        SetMap(spec.Map);

        if (spec.Party == null || spec.Party.Count == 0)
        {
            _game.ActiveMembers[0] = Base.PartyMember.Tom;
            _game.CombatPositions[0] = 1;
        }
        else
        {
            for (int i = 0; i < spec.Party.Count && i < SavedGame.MaxPartySize; i++)
                _game.ActiveMembers[i] = spec.Party[i];
        }

        LoadAllSheetsAndInventories(_game);

        // Seed persisted flags before InitialiseGame.
        foreach (var s in spec.SwitchesToSet) _game.SetSwitch(s, true);
        foreach (var c in spec.ChestsOpen) _game.SetChestOpen(c, true);
        foreach (var d in spec.DoorsOpen) _game.SetDoorOpen(d, true);
        foreach (var n in spec.NpcsDisabled) _game.SetNpcDisabled(n.Map, n.Npc, true);

        // Spells + gold on the loaded sheets.
        var leader = PartyMemberId.None;
        foreach (var member in _game.ActiveMembers)
        {
            if (member.IsNone) continue;
            if (leader.IsNone) leader = member;
            if (_game.Sheets.TryGetValue(member.ToSheet(), out var sheet) && sheet.Magic?.KnownSpells != null)
                foreach (var spell in spec.KnownSpells)
                    if (!sheet.Magic.KnownSpells.Contains(spell))
                        sheet.Magic.KnownSpells.Add(spell);
        }
        if (spec.Gold > 0 && !leader.IsNone
            && _game.Sheets.TryGetValue(leader.ToSheet(), out var ls) && ls.Inventory?.Gold != null)
            ls.Inventory.Gold.Amount = spec.Gold;

        await InitialiseGame();

        // Re-validate the spawn against the LIVE collider and re-jump before the next frame, so an
        // unknown/stale coord can't strand the party in a wall (the crash we saw with raw teleport).
        var collision = TryResolve<ICollisionManager>();
        if (SpawnValidator.TryResolve(collision, _game.PartyX, _game.PartyY, out var vx, out var vy)
            && (vx != _game.PartyX || vy != _game.PartyY))
        {
            _game.PartyX = (ushort)vx;
            _game.PartyY = (ushort)vy;
            Raise(new PartyJumpEvent((ushort)vx, (ushort)vy));
            Raise(new CameraJumpEvent((ushort)vx, (ushort)vy));
            Raise(new PlayerEnteredTileEvent((ushort)vx, (ushort)vy));
        }

        // Words are runtime-only state (not in SavedGame) — seed them after init.
        foreach (var w in spec.WordsKnown)
            Raise(new WordKnownEvent(SwitchOperation.Set, w));

        Info($"[synth] '{spec.Name}' -> map {_game.MapId} ({_game.PartyX},{_game.PartyY})");
    }

    string IdToPath(ushort id)
    {
        var pathResolver = Resolve<IPathResolver>();
        // TODO: This path currently exists in two places: here and Game\Gui\Menus\PickSaveSlot.cs
        return pathResolver.ResolvePath($"$(SAVES)/SAVE.{id:D3}");
    }

    static int GetFormat(string path)
    {
        if (!File.Exists(path))
            return 0;

        using var file = File.OpenRead(path);
        return SavedGame.ReadMark(file);
    }

    AlbionTask LoadGame(ushort id)
    {
        // A corrupt / truncated save must not take the whole game down (serdes throws on
        // short reads). Fail the LOAD, keep the current game state untouched, surface the
        // error — the player just stays where they were.
        SavedGame loaded;
        try
        {
            var path = SavedGameInfo.Mend(Resolve<IFileSystem>(), Assets, IdToPath(id), x => Warn(x));
            if (GetFormat(path) is var format && format > SavedGame.CurrentMark) // Before anything of it is read
                return RaiseA(new ShowMessageEvent(Resolve<ITextFormatter>().Format((TextId)Base.UAlbionString.NewerSavedGame, $"{format}", $"{SavedGame.CurrentMark}")));

            loaded = Assets.LoadSavedGame(path);
            if (loaded == null && Resolve<IFileSystem>().FileExists(IdToPath(id)))
                throw new FormatException("see above");
        }
        catch (Exception ex)
        {
            // The original never guarded it. The current game state is left untouched
            Error($"Failed to load save {id}: corrupt or unreadable save file ({ex.Message})");
            return RaiseA(new ShowMessageEvent(Resolve<ITextFormatter>().Format((TextId)Base.UAlbionString.DamagedSavedGame, $"{id}")));
        }

        if (loaded == null)
            return AlbionTask.CompletedTask;

        if (SickbayDoorRepair.Repair(loaded, Assets) is { } door) // Looks whether there is a mark, the others can add it
            Info(door);
        if (ChainChangeRepair.Repair(loaded, Assets) is { } chains) // First, as all of them look at the mark
            Info(chains);
        if (SpellNumberRepair.Repair(loaded, Assets, Resolve<ISpellManager>()) is { } spells)
            Info(spells);
        if (MapFlagRepair.Repair(loaded, Assets) is { } report)
            Info(report);
        if (HiddenTailRepair.Repair(loaded) is { } tails)
            Info(tails);

        EndSession();
        _game = loaded;
        bool isComplete = _game.ActiveMember != 0;
        _game.CloseGapsInParty();
        if (!isComplete) // See SavedGame.ActiveMember
        {
            SetMap(_game.MapId);
            Array.Clear(_game.ActiveSpells);
        }

        LoadDiscoveredWords(IdToPath(id));
        return InitialiseGame(true);
    }

    // Discovered conversation words are runtime-only in the original (the savegame has no field for
    // them — confirmed by RE in docs/re/RE_WORD_SAVE.md). To keep word-gated quests from breaking across a
    // save/reload (the revival goal), we persist them in a SIDECAR file next to the save — a
    // deliberate QoL deviation with ZERO risk to the vanilla save format / round-trip (the 13 stock
    // saves simply have no sidecar). One numeric WordId per line.
    void LoadDiscoveredWords(string savePath)
    {
        _discoveredWords.Clear();
        try
        {
            var disk = Resolve<IFileSystem>();
            var path = savePath + ".words";
            if (!disk.FileExists(path))
                return;
            foreach (var line in disk.ReadAllLines(path))
                if (int.TryParse(line.Trim(), out var wid) && wid > 0)
                    _discoveredWords.Add(new WordId(AssetType.Word, wid));
        }
        catch (Exception ex) { Error($"[words] sidecar read failed: {ex.Message}"); }
    }

    void SaveDiscoveredWords(IFileSystem disk, string savePath)
    {
        try
        {
            var path = savePath + ".words";
            if (_discoveredWords.Count > 0)
                disk.WriteAllText(path, string.Join("\n", _discoveredWords.Select(w => w.Id)));
            else if (disk.FileExists(path))
                disk.DeleteFile(path);
        }
        catch (Exception ex) { Error($"[words] sidecar write failed: {ex.Message}"); }
    }

    /// <summary>Whoever is being watched by a monster can neither rest nor wait. Those that are somewhere else on the map don't matter (Monster_is_watching)</summary>
    bool IsPartyWatched => TryResolve<IMapManager>()?.Current?.IsPartyWatched == true;

    async AlbionTask OnRest(RestEvent e)
    {
        if (_game == null || _party == null)
            return;

        var tf = Resolve<ITextFormatter>();

        // RE'd rest gating (docs/re/RE_COMBAT.md "Placeholder formulas" item 3): ALL the gates
        // live in the map-menu popup builder (0x2204e), not the executor — map RestMode
        // (mapFlags & 0xC), a monster that sees the party ("too dangerous", 601) and the
        // 3-hour fatigue check ("nobody is tired", 603) only apply to the map-menu rest
        // (hours == 0). Explicit-hour rests (inn SleepInRoom, scripts) run the executor
        // directly like the original's 0x68b05.
        var restMode = TryResolve<IMapManager>()?.Current?.MapData?.RestMode
                       ?? UAlbion.Formats.Assets.Maps.RestMode.RestEightHours;
        bool explicitHours = e.Hours > 0;
        if (!explicitHours)
        {
            if (restMode is UAlbion.Formats.Assets.Maps.RestMode.Wait
                         or UAlbion.Formats.Assets.Maps.RestMode.NoResting)
            {
                Info($"Resting is not available here (RestMode {restMode})");
                return;
            }

            if (IsPartyWatched)
            {
                Raise(new DescriptionTextEvent(tf.Format(Base.SystemText.MapPopup_ItsTooDangerousHere)));
                return;
            }

            if (_game.HoursSinceResting < 3)
            {
                Raise(new DescriptionTextEvent(tf.Format(Base.SystemText.Rest_NobodyInThePartyIsTired)));
                return;
            }

            if (!await RaiseQueryA(new YesNoPromptEvent((TextId)Base.SystemText.MapPopup_ReallyRest)))
                return;
        }

        await MakeCamp(e.Hours, null);
    }

    // Some people have plans of their own for the night, e.g. Sira and Mellthas
    AlbionTask MakeCamp(int hours, int? innPercent) =>
        Resolve<IEventActionManager>().Perform(new EventAction(ActionType.PartySleeps)
        {
            Deed = async () =>
            {
                await SpendNight(hours, innPercent);
                return true;
            }
        }).AsUntyped;

    // The quality of the bed is only given at an inn. There nobody needs his rations.
    async AlbionTask SpendNight(int hours, int? innPercent)
    {
        if (_game == null || _party == null)
            return;

        var picture = AttachChild(new Gui.RestingScreen());
        try { await Sleep(hours, innPercent); }
        finally { picture.Remove(); }
    }

    async AlbionTask Sleep(int hours, int? innPercent)
    {
        // Nobody is exhausted any more, so the illness and the recovery work with the old values
        foreach (var member in _party.StatusBarOrder)
            OnDataChange(new ChangeStatusEvent(member.Id, PlayerCondition.Exhausted, NumericOperation.SetToMinimum));

        if (hours <= 0) // Scripts can say how long
        {
            var restMode = TryResolve<IMapManager>()?.Current?.MapData?.RestMode ?? RestMode.RestEightHours;
            hours = ServiceRules.SleepingTime(Time.Hour, restMode == RestMode.RestEightHours, out bool tillDawn);
            await RaiseA(new ShowMessageEvent(tillDawn ? Base.SystemText.Rest_ThePartyRestsTillDawn : Base.SystemText.Rest_ThePartyRestsForEightHours));
        }

        foreach (var member in _party.StatusBarOrder.ToList())
            await SufferFromIllness(member.Id);

        // They eat what they have together. If it isn't enough, the last ones get nothing and don't recover.
        int food = _party.StatusBarOrder.Sum(x => x.Effective.Inventory.Rations.Amount), eaten = 0;
        foreach (var member in _party.StatusBarOrder.ToList())
        {
            if (innPercent == null && food - eaten < ServiceRules.RationsPerNight)
            {
                OnSetContext(new SetContextEvent(ContextType.Subject, member.Id));
                var text = Resolve<ITextFormatter>().Format(Base.SystemText.Rest_XCannotRecuperateHeHasNoFoodLeft, Assets.LoadCharacterName(member.Effective));
                await RaiseA(new ShowMessageEvent(text));
                continue;
            }

            if (innPercent == null)
                eaten += ServiceRules.RationsPerNight;
            Recuperate(member.Id, innPercent ?? ServiceRules.CampRecoveryPercent);
        }

        if (eaten > 0)
            Raise(new SharePartyFoodEvent(-eaten));

        // Whole hours, also until dawn: whoever goes to sleep at 22:23 gets up at 7:23
        await OnModifyHours(new ModifyHoursEvent(NumericOperation.AddAmount, (ushort)hours));
        ForgetTiredness();
        Info($"The party rests for {hours} hours.");
    }

    /// <summary>What a night gives back. A bad bed only gives a part of it.</summary>
    void Recuperate(PartyMemberId id, int percent)
    {
        if (_party[id] is not { } member)
            return;

        var sheet = member.Effective;
        Heal(new HealEvent(id, (ushort)ServiceRules.Recovery(sheet.Combat.LifePoints.Max, percent, sheet.Attributes.Stamina.Current)));
        if (sheet.Magic.SpellClasses != 0)
            OnDataChange(new DataChangeEvent(id, ChangeProperty.Mana, NumericOperation.AddAmount, (ushort)ServiceRules.Recovery(sheet.Magic.SpellPoints.Max, percent, sheet.Attributes.MagicTalent.Current)));
    }

    // Every night an illness takes away a little of what makes up a person, for good
    async AlbionTask SufferFromIllness(PartyMemberId id)
    {
        var conditions = GetSheet(id.ToSheet()).Combat.Conditions;
        if ((conditions & PlayerConditions.Ill) == 0 || (conditions & PlayerConditions.Unconscious) != 0)
            return;

        var attribute = (PhysicalAttribute)Resolve<IRandom>().Generate(Enum.GetValues<PhysicalAttribute>().Length);
        OnDataChange(new ChangeAttributeEvent(id, attribute, NumericOperation.SubtractAmount, 1));
        OnSetContext(new SetContextEvent(ContextType.Subject, id));
        await RaiseA(new ShowMessageEvent(Base.SystemText.Misc_XIsSickAndHeFeelsHisBodyBeingPermanentlyDamaged));
    }

    /// <summary>In towns one can only wait. It makes nobody tired, and nobody recovers.</summary>
    async AlbionTask OnWait(PartyWaitEvent _)
    {
        if (_game == null)
            return;

        if (IsPartyWatched)
        {
            var tf = Resolve<ITextFormatter>();
            Raise(new DescriptionTextEvent(tf.Format(Base.SystemText.MapPopup_ItsTooDangerousHere)));
            return;
        }

        int hours = await RaiseQueryA(new NumericPromptEvent(Base.SystemText.MapPopup_WaitForHowManyHours, 0, 23));
        if (hours <= 0 || _game == null)
            return;

        await AdvanceTimeInHours(hours);
        Info($"The party waits for {hours} hours.");
    }

    // Things we work out again after loading, but which the original expects to find in the file
    readonly HashSet<AssetId> _notInOriginal = []; // Looking for all of them takes several pictures of the game, and it saves on every map
    void FillInOriginalFields()
    {
        var members = _party.StatusBarOrder.Select(x => x.Id).ToList();
        for (int i = 0; i < SavedGame.MaxPartySize; i++)
            _game.WalkingOrder[i] = (byte)(i < _party.WalkOrder.Count ? members.IndexOf(_party.WalkOrder[i].Id) + 1 : 0);

        _game.ActiveMember = (ushort)(_party.Leader == null ? 0 : members.IndexOf(_party.Leader.Id) + 1);
        _game.SaveExactTime();

        var map = TryResolve<IMapManager>()?.Current?.MapData;
        if (map == null)
            return;

        int music = TryResolve<UAlbion.Game.Audio.ISoundSystem>()?.MapMusic ?? map.SongId.Id; // Events may have changed it
        _game.SongId = music == 0 ? SongId.None : new SongId(AssetType.Song, music);
        _sounds.Save(_game, map);
        if (map is MapData3D map3d && Assets.LoadLabyrinthData(map3d.LabDataId) is { } labyrinth)
        {
            _game.View3D = (TryResolve<IMapManager>()?.Current as Entities.Map3D.DungeonMap)?.SaveView() ?? View3DState.Build(
                _game.PartyX, _game.PartyY,
                map3d.Height - 1, // The first row is made up, see BaseMapData.OffsetY
                labyrinth.EffectiveWallWidth,
                _game.PartyDirection,
                labyrinth.CameraHeight);
        }

        // The original insists that the files inside of a saved game are as long as those it started with. When one is
        // missing, it reads everything behind it from the wrong place. That goes for the unused ones as well.
        for (int id = 1; id < 300; id++)
        {
            var sheetId = new SheetId(AssetType.PartySheet, id);
            if (_game.Sheets.ContainsKey(sheetId) || _notInOriginal.Contains(sheetId))
                continue;

            if (Assets.LoadSheet(sheetId) is { } sheet) _game.Sheets[sheetId] = sheet;
            else _notInOriginal.Add(sheetId);
        }

        for (int id = 100; id < 400; id++)
        {
            var automapId = new AutomapId(id);
            if (_game.Automaps.TryGetValue(automapId, out var bytes) && bytes.Length > 0 || _notInOriginal.Contains(automapId))
                continue;

            if (Assets.LoadAutomap(automapId) is { } automap) _game.Automaps[automapId] = automap.AsBytes;
            else _notInOriginal.Add(automapId);
        }
    }

    bool _isFailureKnown; // Of the automatic saves

    async AlbionTask SaveGame(ushort id, string name, bool isAutomatic)
    {
        if (_game == null)
            return;

        if (CanSave)
            await RaiseA(new InventoryReturnItemInHandEvent()); // There is no place for it in the file

        // If there is no room for it, it would be missing in the file
        if (!CanSave || TryResolve<IInventoryManager>() is { } inventoryManager && !inventoryManager.ItemInHand.Item.IsNone)
        {
            Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format((TextId)Base.UAlbionString.CannotSaveNow)));
            return;
        }

        var disk = Resolve<IFileSystem>();
        var spellManager = Resolve<ISpellManager>();
        _game.Name = name;

        for (int i = 0; i < SavedGame.MaxPartySize; i++)
            _game.ActiveMembers[i] = _party.StatusBarOrder.Count > i
                ? _party.StatusBarOrder[i].Id
                : PartyMemberId.None;

        // Sync the live party position into the header — it's only read on load, so
        // without this the save records wherever the party was when the game started.
        var leader = _party?.Leader;
        if (leader != null)
        {
            var pos = leader.GetPosition();
            var map = TryResolve<IMapManager>()?.Current;
            _game.PartyX = (ushort)pos.X;
            // 2D maps put the tile Y in pos.Y; 3D maps use pos.Z (Y is the camera height).
            _game.PartyY = (ushort)(map?.MapType == UAlbion.Formats.Assets.Maps.MapType.ThreeD ? pos.Z : pos.Y);

            if (map != null)
                _game.PartyDirection = map.PartyDirection;
        }

        _game.MonsterMoveDelay = (ushort)MonsterPause;
        FillInOriginalFields();

        // var key = new AssetId(AssetType.SavedGame, id);
        // Serialize NPC sprites with the LIVE map's gfx type — 3D NPCs are ObjectGroup and must NOT
        // go through the SpriteId path (which throws). Defaults to TwoD if no map is loaded.
        var npcMapType = TryResolve<IMapManager>()?.Current?.MapType ?? UAlbion.Formats.Assets.Maps.MapType.TwoD;
        var path = IdToPath(id);
        SafeWriting how;
        try
        {
            using var _ = LoadTimes.Of("saving");
            how = WriteSave(disk, path, spellManager, npcMapType);
        }
        catch (Exception ex) when (!UAlbion.Core.CoreUtil.IsCriticalException(ex)) // What was there before still is, or a copy of this one
        {
            Error($"The game could not be saved in place {id}: {ex.Message}");
            var fault = Resolve<ITextFormatter>().Format((TextId)Base.UAlbionString.SaveFailed, $"{id}");
            if (isAutomatic && _isFailureKnown) // It may be so on every map. The first time a window, then a line
            {
                Raise(new DescriptionTextEvent(fault));
                return;
            }

            _isFailureKnown |= isAutomatic;
            await RaiseA(new ShowMessageEvent(fault));
            return;
        }

        _isFailureKnown &= !isAutomatic;
        SaveDiscoveredWords(disk, path);
        try { SavedGameInfo.WriteTime(disk, path, DateTimeOffset.Now); }
        catch (Exception ex) { Error($"The time of the saved game could not be written: {ex.Message}"); } // It has its own
        Raise(new GameSavedEvent());
        if (how != SafeWriting.Direct)
            return;

        Warn($"The saved game in place {id} was in use all the time, it has been written over");
        var text = Resolve<ITextFormatter>().Format((TextId)Base.UAlbionString.SavedWhileInUse);
        if (isAutomatic) Raise(new DescriptionTextEvent(text));
        else await RaiseA(new ShowMessageEvent(text));
    }

    SafeWriting WriteSave(IFileSystem disk, string path, ISpellManager spellManager, UAlbion.Formats.Assets.Maps.MapType npcMapType)
    {
        // First all of it into the memory: the saved game that is there may be the only one, and whatever goes wrong here mustn't cost it
        using var stream = new System.IO.MemoryStream();
        using (var aw = AlbionSerdes.CreateWriter(stream))
            Serialise(aw, disk, path, spellManager, npcMapType);

        // The next copy gets the name of the one that is there, and that may be all that is left of this place
        if (SavedGameInfo.Mend(disk, Assets, path, x => Warn(x)) != path)
            throw new System.IO.IOException("the only whole one is a copy beside it, and that can't take its place now");
        return disk.WriteSafely(path, stream.ToArray());
    }

    void Serialise(SerdesNet.ISerdes aw, IFileSystem disk, string path, ISpellManager spellManager, UAlbion.Formats.Assets.Maps.MapType npcMapType)
    {
        // Must use the same mapping the loader uses (ModApplier loads saves with
        // AssetMapping.Global) — an empty mapping throws "Type X is not currently mapped"
        // on the first id conversion and leaves a truncated save file behind.
        if (Environment.GetEnvironmentVariable("UALBION_ANNOTATE_SAVE") == "1")
        {
            // Debug aid: write a field-by-field annotation alongside the save so writer-side
            // offsets can be diffed against the reader's annotation (DumpSave 'a' command).
            using var annotationStream = disk.OpenWriteTruncate(path + ".write.txt");
            using var annotationWriter = new System.IO.StreamWriter(annotationStream);
            using var annotated = new SerdesNet.AnnotationProxySerdes(aw, annotationWriter);
            SavedGame.Serdes(_game, AssetMapping.Global, annotated, spellManager, npcMapType);
        }
        else
        {
            SavedGame.Serdes(_game, AssetMapping.Global, aw, spellManager, npcMapType);
        }
    }

    async AlbionTask InitialiseGame(bool isSavedGame = false)
    {
        // Defensive: never dereference a null _game (a failed/abandoned load). LoadGame already
        // guards the null return, but other entry points (synthetic scenarios) call us too.
        if (_game == null)
        {
            Error("InitialiseGame called with no loaded game state - aborting");
            return;
        }

        _isOver = false;
        _pauseEnd = isSavedGame ? Step + _game.MonsterMoveDelay : 0;

        _party?.Remove();
        _party = AttachChild(new Party(_game.Sheets, GetWriteableInventory, _game.CombatPositions));

        foreach (var member in _game.ActiveMembers)
            if (!member.IsNone)
                _party.AddMember(member);

        await RaiseA(new LoadMapEvent(_game.MapId) { IsSavedGame = isSavedGame });

        Raise(new StartClockEvent());
        var members = _party.StatusBarOrder;
        var leader = _game.ActiveMember >= 1 && _game.ActiveMember <= members.Count ? members[_game.ActiveMember - 1] : _party.Leader;
        Raise(new SetPartyLeaderEvent(leader.Id, 0, 0));
        Raise(new PartyChangedEvent());
        Raise(new PartyJumpEvent(_game.PartyX, _game.PartyY));
        Raise(new CameraJumpEvent(_game.PartyX, _game.PartyY));
        Raise(new PartyTurnEvent(_game.PartyDirection));

        if (isSavedGame) // The party has been standing there all along
        {
            if (TryResolve<IMapManager>()?.Current is Entities.Map3D.DungeonMap dungeon)
                dungeon.RestoreView(_game.View3D);

            if (TryResolve<IMapManager>()?.Current?.MapData is { } map)
            {
                _sounds.Restore(_game, map);
                Raise(new UAlbion.Game.Audio.SetMapMusicEvent(_game.SongId.Id));
                Raise(new UAlbion.Game.Audio.PlayMapMusicEvent());
            }
        }
        else Raise(new PlayerEnteredTileEvent(_game.PartyX, _game.PartyY));
    }

    void ActivateItem(SetSpecialItemActiveEvent e)
    {
        if (e.IsActive)
        {
            if (e.Item == Base.Item.Clock) _game.ActiveItems |= ActiveItems.Clock;
            else if (e.Item == Base.Item.Compass) _game.ActiveItems |= ActiveItems.Compass;
            else if (e.Item == Base.Item.MonsterEye) _game.ActiveItems |= ActiveItems.MonsterEye;
        }
        else
        {
            if (e.Item == Base.Item.Clock) _game.ActiveItems &= ~ActiveItems.Clock;
            else if (e.Item == Base.Item.Compass) _game.ActiveItems &= ~ActiveItems.Compass;
            else if (e.Item == Base.Item.MonsterEye) _game.ActiveItems &= ~ActiveItems.MonsterEye;
        }
    }
}
