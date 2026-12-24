using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Magic;
using UAlbion.Game.State.Player;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// Everything that the maps, conversations and scripts of the original game use has to be implemented. These tests
/// fail when an event or an action that occurs in the data has no handler, or one that does nothing.
/// </summary>
[Collection(GameDataCollection.Name)]
public class EventCoverageTests
{
    readonly ITestOutputHelper _output;
    public EventCoverageTests(ITestOutputHelper output) => _output = output;

    // Events for which doing nothing or giving a fixed answer is right.
    static readonly Dictionary<Type, string> Exceptions = new()
    {
        [typeof(ActionEvent)] = "The head of a chain. Which action starts it is checked below",
        [typeof(OffsetEvent)] = "Points to the event of another tile, followed by LogicalMap.GetOffsetZone. See the test below",
        [typeof(CommentEvent)] = "Comments and empty lines in scripts",
        [typeof(QueryScriptDebugModeEvent)] = "The released game isn't in debug mode",
        [typeof(QueryDemoVersionEvent)] = "This isn't the demo",
    };

    internal static IEnumerable<(AssetId Source, IEvent Event)> EnumerateEvents(IAssetManager assets)
    {
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
            if (assets.LoadMap(id) is BaseMapData map)
                foreach (var node in map.Events)
                    yield return (id, node.Event);

        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet))
            if (assets.LoadEventSet(id) is { } set)
                foreach (var node in set.Events)
                    yield return (id, node.Event);

        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Script))
            if (assets.LoadScript(id) is { } script)
                foreach (var e in script)
                    yield return (id, e);
    }

    [GameDataFact]
    public void EveryUsedEventHasAHandlerTest()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var used = EnumerateEvents(assets)
            .GroupBy(x => x.Event.GetType())
            .Select(x => (Type: x.Key, Count: x.Count(), Example: x.First()))
            .OrderByDescending(x => x.Count)
            .ToList();

        Assert.True(used.Sum(x => x.Count) > 80000, "The data seems to be incomplete");

        var handlers = HandlerScanner.FindHandlers(
            typeof(Component).Assembly,
            typeof(Core.IClock).Assembly,
            typeof(Core.Veldrid.Audio.AudioDevice).Assembly,
            typeof(GameComponent).Assembly,
            typeof(Game.Veldrid.Audio.AudioManager).Assembly);

        var problems = new List<string>();
        foreach (var (type, count, example) in used)
        {
            var found = handlers[type].ToList();
            var working = found.Where(x => HandlerScanner.DoesSomething(x, typeof(IQueryEvent<bool>).IsAssignableFrom(type))).ToList();
            _output.WriteLine($"{count,6} {type.Name,-32} {string.Join(", ", working.Select(x => $"{x.DeclaringType?.Name}.{x.Name}").Distinct())}");
            if (working.Count == 0 && !Exceptions.ContainsKey(type))
                problems.Add($"{type.Name}: {(found.Count == 0 ? "no handler" : "the handler does nothing")}, used {count} times, e.g. \"{example.Event}\" in {example.Source}");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // These are handled by parts that the headless game doesn't have: tiles, people, sound, and the screens for chests,
    // doors and services. For them only the first test applies.
    const string NotRun = """
        Ambient ChangeIcon ChangeNpcMovement Chest Door EndDialogue FadeFromBlack FadeFromWhite FadeToBlack
        FadeToWhite FillScreen FillScreen0 GameUpdate NpcJump NpcLock NpcMove NpcTurn NpcUnlock PartyJump PartyMove
        PartyOff PartyOn PartyTurn PlaceAction ShowMap Song SoundEffect SoundFxOff Spinner Teleport Wipe
        """;

    /// <summary>Runs examples of every event in the data. An event that fails is only logged and skipped in the game.</summary>
    [GameDataFact]
    public void EveryUsedEventRunsTest()
    {
        const int examplesPerType = 4;
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var used = EnumerateEvents(assets).GroupBy(x => x.Event.GetType()).OrderBy(x => x.Key.Name).ToList();
        var problems = new List<string>();
        var notRun = new List<string>();

        foreach (var group in used)
        {
            if (Exceptions.ContainsKey(group.Key))
                continue;

            var examples = group.DistinctBy(x => x.Event.ToString()).ToList();
            for (int i = 0; i < Math.Min(examples.Count, examplesPerType); i++)
            {
                var (source, e) = examples[i * examples.Count / Math.Min(examples.Count, examplesPerType)];
                var game = new HeadlessGame();
                var map = source.Type == AssetType.Map ? (MapId)source : Base.Map.TorontoBegin;
                game.Do(new NewGameEvent(map, 20, 20));
                game.Do("add_party_member PartyMember.Drirr");
                game.Do("add_party_member PartyMember.Sira");
                bool isHandled = game.Exchange.EnumerateRecipients(group.Key).Any(x => x.GetType().Assembly != GetType().Assembly);
                if (!isHandled)
                {
                    notRun.Add(group.Key.Name);
                    break;
                }

                try { RunSingle(game, source, e); }
                catch (Exception ex) { problems.Add($"{e} in {source}: {ex.GetBaseException().Message}"); }
            }
        }

        _output.WriteLine("Not run: " + string.Join(", ", notRun));
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.Equal(
            NotRun.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(x => x + "Event").Order(StringComparer.Ordinal),
            notRun.Order(StringComparer.Ordinal));
    }

    static void RunSingle(HeadlessGame game, AssetId source, IEvent e)
    {
        var texts = source.Type == AssetType.EventSet ? ((EventSetId)source).ToEventText() : game.Maps.Current.MapId.ToMapText();
        var node = e is IBranchingEvent branching ? new BranchNode(0, branching) : new EventNode(0, e);
        var chain = new TriggerChainEvent(new TestEventSet(texts, node), 0, new EventSource(game.Maps.Current.MapId, TriggerType.Normal, 20, 20));
        var task = game.Exchange.RaiseA(chain, null);
        switch (e) // These wait for something that isn't a click
        {
            case EncounterEvent: game.Exchange.Raise(new EndCombatEvent(CombatResult.Victory), null); break;
            case StartDialogueEvent: game.Exchange.Raise(new EndDialogueEvent(), null); break;
            case PromptPlayerNumericEvent: game.Exchange.Raise(new CloseWindowEvent(), null); break;
        }

        // An event chain that leads to the end of the game never comes back
        game.Finish(() => task.IsCompleted || game.Observer.IsGameOver, e.ToString());
    }

    /// <summary>
    /// The sets are asked in the order of the original: in a conversation the partner, otherwise the map and whoever
    /// acts, then the other members of the party, then the common sets, and the default set only when nobody else reacted.
    /// </summary>
    [GameDataFact]
    public void ActionsAskInTheRightOrderTest()
    {
        var game = new HeadlessGame();
        var (map, zone, signal) = FindSignal(game.Assets);
        game.Do(new NewGameEvent(map, 20, 20));
        game.Do("add_party_member PartyMember.Drirr");
        game.Do("add_party_member PartyMember.Sira");
        foreach (var member in game.Party.StatusBarOrder)
            member.SetPositionFunc(() => new System.Numerics.Vector3(zone.X, zone.Y, 0));

        SheetId[] sheets = [Base.PartySheet.Tom, Base.PartySheet.Drirr, Base.PartySheet.Sira, Base.NpcSheet.Riko];
        var sets = sheets
            .Select(x => game.State.GetSheet(x).EventSetId)
            .Concat([Base.EventSet.InventoryItems, Base.EventSet.SpellsUnused, Base.EventSet.FestivalTime])
            .ToArray();
        Assert.DoesNotContain(EventSetId.None, sets);
        foreach (var id in sets)
            AddReaction(game, id, signal);

        var watcher = new ActionWatcher();
        game.Exchange.Attach(watcher);
        List<AssetId> Signal(ActionActor actor, PartyMemberId id)
        {
            watcher.Sets.Clear();
            var action = new EventAction(ActionType.SignalTarget, 0, new AssetId(AssetType.Unknown, signal)) { Actor = actor, ActorId = id };
            var task = game.Exchange.Resolve<IEventActionManager>().Perform(action);
            game.Finish(() => task.IsCompleted, "signal");
            return watcher.Sets;
        }

        var (tom, drirr, sira, riko, items, spells, common) = (sets[0], sets[1], sets[2], sets[3], sets[4], sets[5], sets[6]);
        Assert.Equal([map, tom, drirr, sira, items, spells], Signal(ActionActor.None, PartyMemberId.None));
        Assert.Equal([map, sira, tom, drirr, items, spells], Signal(ActionActor.PartyMember, Base.PartyMember.Sira));

        Speak(game, Tom, game.State.GetSheet(Base.NpcSheet.Riko).Languages);
        var talk = game.Exchange.RaiseA(new StartDialogueEvent((AssetId)(SheetId)Base.NpcSheet.Riko), null);
        Assert.False(talk.IsCompleted);
        Assert.Equal([riko, drirr, sira, items, spells], Signal(ActionActor.PartyMember, Tom));
        game.Exchange.Raise(new EndDialogueEvent(), null);
        game.Finish(() => talk.IsCompleted, "talking");

        Assert.DoesNotContain(common, watcher.Sets);
        game = new HeadlessGame(); // Here nobody but the default set reacts
        game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20));
        AddReaction(game, common, signal);
        watcher = new ActionWatcher();
        game.Exchange.Attach(watcher);
        Assert.Equal([common], Signal(ActionActor.None, PartyMemberId.None));
    }

    static (MapId Map, MapEventZone Zone, int Signal) FindSignal(IAssetManager assets)
    {
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
        {
            if (assets.LoadMap(id) is not BaseMapData map)
                continue;

            var zones = new List<MapEventZone>();
            map.GetZonesOfType(zones, TriggerTypes.Action);
            foreach (var zone in zones)
                if (zone.Node?.Event is ActionEvent { ActionType: ActionType.SignalTarget } e)
                    return (id, zone, e.Argument.Id);
        }

        throw new InvalidOperationException("No map waits for a signal");
    }

    // The set is changed in the cache of the asset system, a new game loads it again
    static void AddReaction(HeadlessGame game, EventSetId id, int signal)
    {
        var set = game.Assets.LoadEventSet(id);
        Assert.Same(set, game.Assets.LoadEventSet(id));
        var e = new ActionEvent(ActionType.SignalTarget, 0, new AssetId(AssetType.Unknown, signal), 255);
        set.Chains.Add((ushort)set.Events.Count);
        set.Events.Add(new EventNode((ushort)set.Events.Count, e));
        typeof(EventSet).GetMethod("BuildChainMapping", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(set, null);
    }

    [GameDataFact]
    public void OffsetEventsAreAlwaysFirstTest() // Otherwise they would need a handler
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        int count = 0;
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
        {
            if (assets.LoadMap(id) is not BaseMapData map)
                continue;

            count += map.Events.Count(x => x.Event is OffsetEvent);
            Assert.DoesNotContain(map.Events, x => x.Next?.Event is OffsetEvent || x is IBranchNode { NextIfFalse.Event: OffsetEvent });
        }

        Assert.True(count > 700);
    }

    [GameDataFact]
    public void ScannerRecognisesStubsTest()
    {
        var handlers = HandlerScanner.FindHandlers(typeof(StubComponent).Assembly);
        Assert.False(HandlerScanner.DoesSomething(Assert.Single(handlers[typeof(SignalEvent)])));
        Assert.False(HandlerScanner.DoesSomething(Assert.Single(handlers[typeof(SpinnerEvent)])));
        Assert.False(HandlerScanner.DoesSomething(Assert.Single(handlers[typeof(QueryScriptDebugModeEvent)]), true));
        Assert.True(HandlerScanner.DoesSomething(Assert.Single(handlers[typeof(WipeEvent)])));
        Assert.False(HandlerScanner.DoesSomething(Assert.Single(handlers[typeof(PauseEvent)])));
        Assert.True(HandlerScanner.DoesSomething(Assert.Single(handlers[typeof(StopAnimEvent)])));
        Assert.Empty(handlers[typeof(SimpleChestEvent)]);
    }

    class StubComponent : Component
    {
        int _count;
        void Describe(object o) => Info($"{o}");
        void Count() => _count++;
        public StubComponent()
        {
            On<SignalEvent>(e => Info($"Not implemented: {e} {_count}"));
            OnAsync<SpinnerEvent>(_ => AlbionTask.CompletedTask);
            OnQuery<QueryScriptDebugModeEvent, bool>(_ => false);
            On<WipeEvent>(e => _count += e.Value);
            On<PauseEvent>(e => Describe(e)); // Calling something else doesn't make it better
            On<StopAnimEvent>(_ => Count());
        }
    }

    [GameDataFact]
    public void EveryUsedActionIsPerformedTest()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var used = EnumerateEvents(assets)
            .Select(x => x.Event)
            .OfType<ActionEvent>()
            .Select(x => x.ActionType)
            .Where(x => x != ActionType.AskToJoin) // Konny has an answer to it, but the original never offers that question either
            .Distinct()
            .Order()
            .ToList();

        Assert.Equal(18, used.Count);
        var problems = new List<string>();
        foreach (var type in used)
        {
            if (!Scenarios.TryGetValue(type, out var scenario))
            {
                problems.Add($"{type}: used by the data, but nobody knows how to perform it");
                continue;
            }

            var game = new HeadlessGame();
            game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20));
            var watcher = new ActionWatcher();
            game.Exchange.Attach(watcher);
            scenario(game);
            _output.WriteLine($"{type}: {string.Join("; ", watcher.Chains)}");
            if (!watcher.Types.Contains(type))
                problems.Add($"{type}: performed, but the chain in the data didn't run");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    class ActionWatcher : Component
    {
        public HashSet<ActionType> Types { get; } = [];
        public List<string> Chains { get; } = [];
        public List<AssetId> Sets { get; } = [];
        public ActionWatcher() => On<TriggerChainEvent>(e =>
        {
            if (e.Action == null)
                return;
            Types.Add(e.Action.Type);
            Sets.Add(e.EventSet.Id);
            Chains.Add($"{e.EventSet.Id} {e.EventSet.Events[e.EntryPoint].Event}");
        });
    }

    static readonly PartyMemberId Tom = Base.PartyMember.Tom;
    static InventorySlotId Slot(PartyMemberId owner, ItemSlotId slot) => new(new InventoryId(owner), slot);

    static void Give(HeadlessGame game, PartyMemberId id, ItemId item) =>
        game.Do(new ChangeItemEvent((TargetId)id, item, NumericOperation.AddAmount, 1));

    static ItemSlotId Find(HeadlessGame game, PartyMemberId id, ItemId item) =>
        ((Inventory)game.State.GetSheet(id.ToSheet()).Inventory).EnumerateAll().OfType<ItemSlot>().First(x => x.Item == item).Id.Slot;

    static void Click(HeadlessGame game, InventorySlotId slot) => game.Do(new InventorySwapEvent(slot.Id, slot.Slot));

    // Each of these does what the player would do, by way of the same events as the user interface
    static readonly Dictionary<ActionType, Action<HeadlessGame>> Scenarios = new()
    {
        [ActionType.StartDialogue] = game => Talk(game, Base.NpcSheet.Christine),
        [ActionType.FinishDialogue] = game => Talk(game, Base.NpcSheet.Christine, BlockId.Farewell),
        [ActionType.Word] = game => Talk(game, Base.NpcSheet.Riko, BlockId.QueryWord, "RIKO"),
        [ActionType.UnknownWord] = game => Talk(game, Base.NpcSheet.Riko, BlockId.QueryWord, "QWERTZ"),
        [ActionType.AnyWord] = game => Talk(game, Base.NpcSheet.Garris, BlockId.QueryWord, WordText(game, 200)),
        [ActionType.AskAboutItem] = game =>
        {
            Give(game, Tom, Base.Item.Pistol);
            Talk(game, Base.NpcSheet.ColonelPriver2, BlockId.QueryItem, ItemName(game, Base.Item.Pistol));
        },
        [ActionType.DialogueLine] = game => Talk(game, Base.NpcSheet.Konny, BlockId.Farewell), // She asks something first
        [ActionType.AskToLeave] = game =>
        {
            game.Do("add_party_member PartyMember.Drirr");
            Speak(game, Tom, PlayerLanguages.Iskai);
            game.Do("switch Set Switch.Switch599"); // Only from here on he can be sent away
            game.Do("switch Set Switch.Switch77");
            Talk(game, Base.PartySheet.Drirr, BlockId.AskToLeave);
            Assert.DoesNotContain("Drirr", game.Members);
        },
        [ActionType.SignalTarget] = game => game.Do("signal 100"),
        [ActionType.UseItem] = game =>
        {
            Give(game, Tom, Base.Item.Torch);
            game.Do(new UseItemEvent(Slot(Tom, Find(game, Tom, Base.Item.Torch))));
            Assert.Contains(game.State.GetSheet(Base.PartySheet.Tom).Inventory.EnumerateAll(), x => x.Item == Base.Item.TorchBurning);
        },
        [ActionType.DropItem] = game =>
        {
            Give(game, Tom, Base.Item.TheSeed);
            var slot = Find(game, Tom, Base.Item.TheSeed);
            Click(game, Slot(Tom, slot));
            // The script forbids it
            Assert.Equal(slot, Find(game, Tom, Base.Item.TheSeed));
            Assert.True(game.Exchange.Resolve<IInventoryManager>().ItemInHand.Item.IsNone);
        },
        [ActionType.EquipItem] = game =>
        {
            Give(game, Tom, Base.Item.WhiteRing);
            Click(game, Slot(Tom, Find(game, Tom, Base.Item.WhiteRing)));
            Click(game, Slot(Tom, ItemSlotId.RightFinger));
        },
        [ActionType.UnequipItem] = game =>
        {
            var harriet = (PartyMemberId)Base.PartyMember.Harriet;
            game.Do("add_party_member PartyMember.Harriet");
            Click(game, Slot(harriet, Find(game, harriet, Base.Item.GoddesssAmulet)));
            Assert.Equal(ItemSlotId.Neck, Find(game, harriet, Base.Item.GoddesssAmulet));
        },
        [ActionType.PlacedItemInChest] = game =>
        {
            game.Do(new LoadMapEvent(Base.Map.TorontoPart1));
            Give(game, Tom, Base.Item.Pistol);
            int before = game.State.GetSheet(Base.PartySheet.Tom).Combat.ExperiencePoints;
            Click(game, Slot(Tom, Find(game, Tom, Base.Item.Pistol)));
            Click(game, new InventorySlotId(new InventoryId((ChestId)Base.Chest.Unknown1_Empty), ItemSlotId.Slot0));
            Assert.Equal(before + 250, game.State.GetSheet(Base.PartySheet.Tom).Combat.ExperiencePoints);
        },
        [ActionType.CastSpell] = game => CastWithoutSeed(game, (sira, spell) =>
            game.Do(new CastPartySpellEvent(sira, spell, sira))),
        // The battle itself needs a scene, so use the same call here
        [ActionType.CombatSpell] = game => CastWithoutSeed(game, (sira, spell) =>
        {
            var task = game.Exchange.Resolve<IEventActionManager>().Perform(
                EventAction.ForSpell(ActionType.CombatSpell, game.Assets.LoadSpell(spell), sira, () => throw new InvalidOperationException("Should be forbidden")));
            game.Finish(() => task.IsCompleted, "combat spell");
        }),
        [ActionType.CombatantDies] = game =>
        {
            game.Do("add_party_member PartyMember.Drirr");
            var task = game.Exchange.Resolve<IEventActionManager>().Perform(new EventAction(ActionType.CombatantDies)
            {
                Actor = ActionActor.PartyMember,
                ActorId = Base.PartyMember.Drirr,
                InCombat = true
            });
            game.Finish(() => task.IsCompleted, "death of a friend");
        },
        [ActionType.PartySleeps] = game =>
        {
            game.Do("add_party_member PartyMember.Sira");
            game.Do("add_party_member PartyMember.Mellthas");
            var before = game.State.Time;
            game.Do("rest 8");
            Assert.True(game.State.GetSwitch(Base.Switch.SiraAndMellthasTogether));
            Assert.Equal(8, (game.State.Time - before).TotalHours);
        },
    };

    static void CastWithoutSeed(HeadlessGame game, Action<PartyMemberId, SpellId> cast)
    {
        var sira = (PartyMemberId)Base.PartyMember.Sira;
        game.Do("add_party_member PartyMember.Sira");
        var spell = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Spell)
            .Select(x => game.Assets.LoadSpell(x))
            .First(x => x is { Class: Formats.Assets.SpellClass.DjiKas, OffsetInClass: > 0, Cost: > 0 }).Id;

        // She does carry some
        game.Do("change_item PartyMember.Sira Item.TriifalaiSeed SetToMinimum");
        int points = game.State.GetSheet(Base.PartySheet.Sira).Magic.SpellPoints.Current;
        cast(sira, spell);
        Assert.Equal(points, game.State.GetSheet(Base.PartySheet.Sira).Magic.SpellPoints.Current);
    }

    static void Speak(HeadlessGame game, PartyMemberId id, PlayerLanguages languages) =>
        ((CharacterSheet)game.State.GetSheet(id.ToSheet())).Languages |= languages;

    static string ItemName(HeadlessGame game, ItemId item) => game.Assets.LoadStringSafe(game.Assets.LoadItem(item).Name);
    static string WordText(HeadlessGame game, WordId word) => game.Assets.LoadStringSafe(word);
    static string WordText(HeadlessGame game, int number) => WordText(game, new WordId(AssetType.Word, number));

    // Start a conversation, pick one of the standard options, play on and say goodbye
    internal static List<string> Talk(HeadlessGame game, SheetId partner, BlockId option = BlockId.MainText, string word = null)
    {
        Speak(game, Tom, game.Assets.LoadSheet(partner).Languages);
        var player = new ConversationPlayer(option, word);
        game.Exchange.Attach(player);
        var task = game.Exchange.RaiseA(partner.Type == AssetType.PartySheet
            ? new StartPartyDialogueEvent(new PartyMemberId(AssetType.PartyMember, partner.Id))
            : new StartDialogueEvent((AssetId)partner), null);

        player.Play(game, () => task.IsCompleted);
        player.Remove();
        return player.Said;
    }
}
