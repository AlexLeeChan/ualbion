using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// The time stands still until a deed from the menu of the right button is over. So nothing that it starts may wait for the running
/// time, or the game would never go on. All chains of the original's maps and conversations that can be started there are sorted by
/// what happens in them, and some of each kind are played to the end (all of them with the variable ALBION_ALL_CHAINS).
/// </summary>
[Collection(GameDataCollection.Name)]
public class MapMenuChainTests(ITestOutputHelper output)
{
    static readonly TriggerType[] Verbs = [TriggerType.Examine, TriggerType.Manipulate, TriggerType.Take, TriggerType.UseItem, TriggerType.TalkTo];

    /// <param name="Way">What the questions on the way to the wanted event have to answer</param>
    /// <param name="Set">If it happens in a conversation: with these events of the person</param>
    sealed record Candidate(MapId Map, TriggerType Verb, int X, int Y, int Person, IEvent Wanted, List<(IEvent Question, bool Answer)> Way, EventSetId Set = default, ActionEvent Topic = null)
    {
        /// <summary>The answers that lead there: what to say to which question of the person</summary>
        public Dictionary<ushort, BlockId> Answers { get; init; } = [];

        /// <summary>What the talk begins with, a word or a thing. Otherwise the person asks first</summary>
        public ActionEvent Beginning { get; init; } = Topic;

        /// <summary>The talk isn't led there, the wanted event just happens in it. For those that need too much of a history</summary>
        public bool IsShortcut { get; init; }
    }

    /// <summary>
    /// The way through a talk from the greeting to a certain answer, found backwards: which chain asks the question that it belongs to, and
    /// what has to be said for that one. Null if the person never asks it.
    /// </summary>
    static Candidate WithRoute(IEventSet set, Candidate goal)
    {
        static bool IsQuestion(IEvent e, int number) => e is TextEvent
        {
            Location: TextLocation.Conversation or TextLocation.ConversationQuery or TextLocation.ConversationOptions or TextLocation.DefaultQuery
        } text && text.SubId == number;

        if (goal.Topic is not { ActionType: ActionType.DialogueLine })
            return goal;

        var seen = new HashSet<(int, byte)>();
        var open = new Queue<(ActionEvent Topic, List<(IEvent, bool)> Way, Dictionary<ushort, BlockId> Answers)>();
        open.Enqueue((goal.Topic, goal.Way, []));
        while (open.TryDequeue(out var item))
        {
            var (topic, way, answers) = item;
            if (topic is not { ActionType: ActionType.DialogueLine })
                return goal with { Way = way, Answers = answers, Beginning = topic };

            if (!seen.Add((topic.Argument.Id, topic.Block)))
                continue;

            foreach (var chain in set.Chains.Where(x => x < set.Events.Count).Distinct())
            {
                if (set.Events[chain].Event is not ActionEvent { ActionType: ActionType.StartDialogue or ActionType.DialogueLine or ActionType.Word or ActionType.AskAboutItem } earlier)
                    continue;
                foreach (var (_, before) in Explore(set.Events[chain], TriggerType.TalkTo).Where(x => IsQuestion(x.Event, topic.Argument.Id)))
                    open.Enqueue((earlier, [.. before, .. way], new(answers) { [(ushort)topic.Argument.Id] = (BlockId)topic.Block }));
            }
        }

        return null;
    }

    static IEnumerable<string> GetKinds(IEvent e, BaseMapData map) => e switch
    {
        DoScriptEvent => ["scene"],
        PauseEvent => ["pause"],
        TeleportEvent t => [t.MapId.IsNone || t.MapId == map.Id ? "jump on the map" : "other map"],
        EncounterEvent => ["fight"],
        PlayAnimationEvent => ["animation"],
        PlaceActionEvent { Type: PlaceActionType.SleepInRoom } => ["night"],
        PlaceActionEvent => ["service"],
        DoorEvent => ["lock"],
        ChestEvent => ["chest"],
        ChangeIconEvent { ChangeType: IconChangeType.Wall } when map.MapType == MapType.ThreeD => ["wall or door in 3D"],
        WipeEvent => ["fade"],
        _ => []
    };

    /// <summary>All events that can follow, each with the answers that lead there</summary>
    static IEnumerable<(IEvent Event, List<(IEvent, bool)> Way)> Explore(IEventNode start, TriggerType verb)
    {
        var seen = new HashSet<IEventNode>();
        var open = new Queue<(IEventNode, List<(IEvent, bool)>)>([(start, [])]);
        while (open.TryDequeue(out var item))
        {
            var (node, way) = item;
            if (node == null || !seen.Add(node))
                continue;

            yield return (node.Event, way);
            if (node is IBranchNode branch && node.Event is QueryVerbEvent asked)
                open.Enqueue((asked.TriggerType == verb ? node.Next : branch.NextIfFalse, way)); // Only one side is possible
            else if (node is IBranchNode question)
            {
                open.Enqueue((node.Next, [.. way, (node.Event, true)]));
                open.Enqueue((question.NextIfFalse, [.. way, (node.Event, false)]));
            }
            else open.Enqueue((node.Next, way));
        }
    }

    static Dictionary<(TriggerType Verb, string Kind), List<Candidate>> Collect(IAssetManager assets)
    {
        var result = new Dictionary<(TriggerType, string), List<Candidate>>();
        void Add(TriggerType verb, string kind, Candidate c)
        {
            if (!result.TryGetValue((verb, kind), out var list))
                result[(verb, kind)] = list = [];
            list.Add(c);
        }

        // Conversations in which more happens than talk, by the person
        var maps = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => assets.LoadMap((MapId)x)).OfType<BaseMapData>().ToList();
        var eventSets = AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet).Select(x => assets.LoadEventSet((EventSetId)x)).Where(x => x != null).ToList();
        var newSets = maps.SelectMany(x => x.Events).Concat(eventSets.SelectMany(x => x.Events)).Select(x => x.Event).OfType<ChangeEventSetEvent>()
            .ToLookup(x => (AssetId)x.Target, x => x.EventSet);

        foreach (var map in maps)
        {
            var zones = new List<MapEventZone>();
            foreach (var verb in Verbs)
            {
                zones.Clear();
                map.GetZonesOfType(zones, verb.ToBitField());
                foreach (var zone in zones.Where(x => x.Node != null && !x.Global).GroupBy(x => x.Node).Select(x => x.First()))
                    AddAll(verb, zone.X, zone.Y, -1, zone.Node);
            }

            for (int i = 0; i < map.Npcs.Count; i++)
            {
                var person = map.Npcs[i];
                if (person.IsUnused)
                    continue;

                if (person.Node != null)
                    foreach (var verb in Verbs.Where(x => (person.Triggers & x.ToBitField()) != 0))
                        AddAll(verb, 0, 0, i, person.Node);
                else if (person.Id.Type == AssetType.NpcSheet)
                    AddTalk(i, person.Id, []);
            }

            void AddAll(TriggerType verb, int x, int y, int person, IEventNode node)
            {
                var kinds = new HashSet<string>();
                foreach (var (e, way) in Explore(node, verb))
                {
                    foreach (var kind in GetKinds(e, map))
                        if (kinds.Add(kind))
                            Add(verb, kind, new Candidate(map.Id, verb, x, y, person, e, way));
                    if (e is StartDialogueEvent talk && person >= 0)
                        AddTalk(person, talk.NpcId, way);
                }
            }

            void AddTalk(int person, AssetId sheetId, List<(IEvent, bool)> before)
            {
                var sheet = assets.LoadSheet((SheetId)sheetId);
                if (sheet == null)
                    return;
                foreach (var setId in newSets[sheetId].Append(sheet.EventSetId).Distinct())
                {
                    if (assets.LoadEventSet(setId) is not { } set)
                        continue;
                    foreach (var chain in set.Chains.Where(x => x < set.Events.Count).Distinct())
                    {
                        var kinds = new HashSet<string>();
                        foreach (var (e, way) in Explore(set.Events[chain], TriggerType.TalkTo))
                            foreach (var kind in GetKinds(e, map))
                                if (kinds.Add(kind))
                                    Add(TriggerType.TalkTo, "talk, then " + kind, new Candidate(map.Id, TriggerType.TalkTo, 0, 0, person, e, [.. before, .. way], setId, set.Events[chain].Event as ActionEvent));
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Makes the questions on the way answer as they have to. Those about chance or time are left to themselves</summary>
    static void Prepare(HeadlessGame game, Candidate c)
    {
        const string tom = "PartyMember.Tom";
        game.Do($"change_language {tom} Iskai SetToMaximum");
        game.Do($"change_language {tom} Celtic SetToMaximum");
        if (!c.Set.IsNone)
            game.Do($"change {tom} Gold SetAmount 20000"); // Many things have their price
        foreach (var (question, answer) in c.Way)
        {
            switch (question)
            {
                case QuerySwitchEvent e: game.Do($"switch {(answer ? "Set" : "Clear")} {e.SwitchId}"); break;
                case QueryTickerEvent e:
                    int value = answer
                        ? e.Operation is QueryOperation.GreaterThan ? e.Immediate + 1 : e.Operation is QueryOperation.LessThan ? Math.Max(0, e.Immediate - 1) : e.Immediate
                        : e.Operation is QueryOperation.GreaterThan or QueryOperation.GreaterThanOrEqual ? 0 : e.Immediate + 1;
                    game.Do($"ticker {e.TickerId} SetAmount {Math.Min(255, value)}");
                    break;
                case QueryHasItemEvent e when answer: game.Do($"change_item {tom} {e.ItemId} AddAmount {Math.Max(1, (int)e.Immediate)}"); break;
                case QueryUsedItemEvent e when answer: game.Do($"change_item {tom} {e.ItemId} AddAmount 1"); break;
                case QueryConsciousEvent e when answer: Join(e.PartyMemberId); break;
                case QueryHasPartyMemberEvent e when answer: Join(e.PartyMemberId); break;
                case QueryGoldEvent: game.Do($"change {tom} Gold SetAmount {(answer ? 20000 : 0)}"); break;
                case QueryLeaderEvent e when answer: Join(e.PartyMemberId); game.Do($"set_party_leader {e.PartyMemberId}"); break;
            }
        }

        if (c.Beginning is { ActionType: ActionType.AskAboutItem, Argument: { Type: AssetType.Item, Id: < 1000 } thing })
            game.Do($"change_item {tom} {thing} AddAmount 1");

        void Join(PartyMemberId id)
        {
            if (game.Party[id] == null && game.State.GetSheet(id.ToSheet()) != null && game.Party.StatusBarOrder.Count < 6)
                game.Do($"add_party_member {id}");
        }
    }

    /// <summary>
    /// Compares what is said with what can be read. Every text belongs to whoever says it: the set, the map or the scene whose chain has
    /// just come to it. Portraits of those who aren't there or are unconscious don't speak, so only the texts of the narrator and of the
    /// people on the map count.
    /// </summary>
    sealed class Listener : Component
    {
        readonly List<(string Letters, string Description)> _pending = [];
        public int Count { get; private set; }
        public IEnumerable<string> Missing => _pending.Select(x => x.Description);

        public Listener()
        {
            On<TextEvent>(e =>
            {
                if (e.Location == TextLocation.NoPortrait || e.Location is TextLocation.PortraitLeft or TextLocation.PortraitLeft2 && e.Speaker.Type == AssetType.NpcSheet)
                    Expect(e.SubId, null);
                else if (e.Location is TextLocation.Conversation or TextLocation.ConversationQuery)
                    Expect(e.SubId, BlockId.MainText);
            });
            On<NpcTextEvent>(e => Expect(e.TextId, null));
        }

        void Expect(ushort number, BlockId? part)
        {
            if (Context is not EventContext { EventSet: { } set } context)
                return;

            var id = new StringId(set.StringSetId, number);
            var blocks = Resolve<UAlbion.Game.Text.ITextFormatter>().Format(id).GetBlocks().Where(x => part == null || x.BlockId == part);
            var letters = ConversationPlayer.Letters(string.Concat(blocks.Select(x => x.Text)));
            if (letters.Length == 0)
                return;

            Count++;
            _pending.Add((letters[..Math.Min(24, letters.Length)], $"{id} said by {set.Id} at {context.Node?.Id}"));
        }

        public void Look(HeadlessGame game)
        {
            if (_pending.Count == 0)
                return;

            var shown = ConversationPlayer.Letters(string.Concat(ConversationPlayer
                .Descendants((IComponent)game.Exchange.Resolve<ISceneManager>().ActiveScene)
                .OfType<UAlbion.Game.Gui.Text.UiTextBlock>().Select(x => x.Block.Text)));
            _pending.RemoveAll(x => shown.Contains(x.Letters, StringComparison.Ordinal));
        }
    }

    /// <summary>Plays one deed. Null if the game goes on afterwards, and whether the wanted event was reached</summary>
    static (string Problem, bool Reached) Play(Candidate c, int attempt, Listener listener = null, CombatResult combat = CombatResult.Victory)
    {
        var random = new Random(attempt);
        var game = new HeadlessGame(true);
        game.Exchange.Attach(new Game.Gui.Controls.ContextMenu());
        var events = game.Exchange.Resolve<IEventManager>();
        var clock = game.Exchange.Resolve<IClock>();
        var (x, y) = c.Person < 0 ? (c.X, c.Y) : (20, 20);
        _ = game.Exchange.RaiseA(new NewGameEvent(c.Map, (ushort)Math.Max(1, x), (ushort)Math.Max(1, y + 1)), null);
        ConversationPlayer talker = null;
        var tool = c.Way.Where(q => q.Answer).Select(q => q.Question).OfType<QueryUsedItemEvent>().FirstOrDefault();
        if (!GoOn(1500))
            return (null, false); // The arrival alone leads somewhere else, that is not the question here

        if (game.Exchange.Resolve<IMapManager>().Current?.MapId != c.Map || game.Scene is not (SceneId.World2D or SceneId.World3D))
            return (null, false);

        Prepare(game, c);
        if (c.Person >= 0)
            game.Do($"npc_on {c.Person}");
        if (!c.Set.IsNone)
        {
            var sheet = game.State.Npcs[c.Person].Id;
            if (sheet.Type == AssetType.NpcSheet)
                game.Do($"change_eventset {sheet} {c.Set} SetAmount");
        }

        // The first question of a conversation is often a word or a thing
        var (wanted, input) = c.Beginning switch
        {
            { ActionType: ActionType.Word } t => (BlockId.QueryWord, game.Assets.LoadStringSafe((TextId)t.Argument)),
            { ActionType: ActionType.AskAboutItem, Argument: { Type: AssetType.Item, Id: < 1000 } thing } => (BlockId.QueryItem, game.Assets.LoadStringSafe(game.Assets.LoadItem((ItemId)thing).Name)),
            _ => (BlockId.MainText, null)
        };
        ushort question = 0;
        var given = new HashSet<ushort>(); // Every answer once, somebody who sells rooms could go on for ever
        game.Exchange.Attach(new AdHocComponent("questions", a => a.On<TextEvent>(e =>
        {
            if (e.Location is TextLocation.Conversation or TextLocation.ConversationQuery or TextLocation.ConversationOptions or TextLocation.DefaultQuery)
                question = e.SubId;
        })));
        talker = new ConversationPlayer(wanted, input, attempt) { Answer = () => given.Add(question) && c.Answers.TryGetValue(question, out var answer) ? answer : null };
        game.Exchange.Attach(talker);
        if (listener != null && !c.IsShortcut)
            game.Exchange.Attach(listener);

        bool reached = false;
        game.Exchange.Attach(new AdHocComponent("watcher", a =>
        {
            a.On<DoScriptEvent>(See); a.On<PauseEvent>(See); a.On<TeleportEvent>(See); a.On<EncounterEvent>(See); a.On<PlayAnimationEvent>(See);
            a.On<PlaceActionEvent>(See); a.On<ChangeIconEvent>(See); a.On<WipeEvent>(See); a.On<DoorEvent>(See); a.On<ChestEvent>(See);
        }));
        void See(IEvent e) => reached |= ReferenceEquals(e, c.Wanted) || e.ToString() == c.Wanted.ToString();

        IEvent deed = c.Person < 0 ? new TriggerMapTileEvent(c.Verb, c.X, c.Y)
            : game.State.Npcs[c.Person].EventIndex != EventNode.UnusedEventId ? new TriggerPersonEvent(c.Verb, (byte)c.Person)
            : game.Scene == SceneId.World3D ? new TalkTo3DEvent((byte)c.Person)
            : new TalkTo2DEvent((byte)c.Person);

        MapMenuTests.Choose(game, deed);
        if (c.IsShortcut)
        {
            var talks = game.Exchange.Resolve<UAlbion.Game.Gui.Text.IConversationManager>();
            for (int i = 0; i < 200 && talks.Conversation == null; i++)
            {
                game.Exchange.Raise(new DismissMessageEvent(), null);
                game.Run(0.2f);
            }

            if (talks.Conversation == null)
                return (null, false);
            var set = game.Assets.LoadEventSet(c.Set);
            var node = set.Events.First(e => e.Event.ToString() == c.Wanted.ToString());
            if (listener != null)
                game.Exchange.Attach(listener);
            _ = game.Exchange.RaiseA(new TriggerChainEvent(set, node.Id, new EventSource(c.Set, TriggerType.Action)), null);
        }

        if (listener != null)
            game.Run(0.2f); // Until the first text is there

        bool goesOn = GoOn(listener == null ? 4000 : 1500);
        if (goesOn && combat == CombatResult.PartyKilled)
        {
            // Whoever has lost sees the last film and starts another game
            for (int i = 0; i < 300 && game.Scene != SceneId.MainMenu; i++)
            {
                game.Exchange.Raise(new SkipFilmEvent(true), null);
                game.Exchange.Raise(new DismissMessageEvent(), null);
                game.Run(0.2f);
            }

            if (game.Scene != SceneId.MainMenu)
                return ($"No main menu after the defeat, but {game.Scene}", reached);
            _ = game.Exchange.RaiseA(new NewGameEvent(Base.Map.Jirinaar, 56, 18), null);
            game.Run(0.5f);
        }

        if (c.IsShortcut)
            return (null, reached); // A talk that was waiting for an answer can't end properly when it's interrupted like that

        if (goesOn && listener != null && game.Exchange.Resolve<UAlbion.Game.Gui.Text.IConversationManager>().Conversation is { } talk)
            return ($"The talk with {talk.Partner.Id} is still open on {game.Exchange.Resolve<IMapManager>().Current?.MapId}, {game.Scene}", reached);

        return goesOn
            ? (null, reached)
            : ($"{c.Map} {c.Verb} {(c.Person < 0 ? $"{c.X},{c.Y}" : $"person {c.Person}")} for {c.Wanted}: clock {(clock.IsRunning ? "runs" : "stands")}, {game.Scene}, "
               + string.Join("; ", events.Contexts.Select(q => $"{q.EventSet.Id} {q.Node}")) + ", windows " + string.Join(" ", game.Windows.Select(q => q.GetType().Name)), reached);

        // Like a player who reads everything and answers something. It is over when he can walk again
        bool GoOn(int limit)
        {
            for (int i = 0; i < limit; i++)
            {
                if (game.Observer.IsGameOver || game.Scene == SceneId.MainMenu && events.Contexts.Count == 0)
                    return true;
                if (i > 3 && game.Scene is SceneId.World2D or SceneId.World3D && events.Contexts.Count == 0 && clock.IsRunning)
                    return true;

                listener?.Look(game);
                if (game.Scene == SceneId.Combat)
                    _ = game.Exchange.RaiseA(new EndCombatEvent(combat), null);
                if (game.Scene == SceneId.Inventory)
                    game.Exchange.Raise(new InventoryCloseEvent(), null);

                int choice = tool == null ? -1 : game.Windows.OfType<ItemPromptDialog>().FirstOrDefault()?.Options.ToList().FindIndex(o => o.Slot.Item == tool.ItemId) ?? -1;
                if (choice >= 0)
                    game.Exchange.Raise(new RespondEvent(choice + 1), null);
                else if (listener != null && game.Windows.Any(w => w.GetType().Name == "NumericPromptDialog"))
                    game.Exchange.Raise(new CloseWindowEvent(), null); // Confirms the number
                else if (talker != null && game.Exchange.Resolve<UAlbion.Game.Gui.Text.IConversationManager>().Conversation != null)
                    talker.Step(game);
                else if (listener != null) // Reads one after the other, so that nothing is closed before it was seen
                {
                    if (i % 4 == 3)
                        game.Exchange.Raise(new RespondEvent(1), null);
                    else if (i % 16 == 14)
                        game.Exchange.Raise(new CloseWindowEvent(), null);
                    else
                        game.Exchange.Raise(new DismissMessageEvent(), null);
                }
                else
                {
                    game.Exchange.Raise(new DismissMessageEvent(), null);
                    game.Exchange.Raise(new RespondEvent(i % 20 < 15 ? 1 : 1 + random.Next(4)), null);
                    if (i % 5 == 4)
                        game.Exchange.Raise(new CloseWindowEvent(), null);
                }

                listener?.Look(game);
                game.Exchange.Raise(new SkipFilmEvent(true), null);
                game.Exchange.Raise(new IdleClockEvent(), null);
                game.Run(0.2f);
                listener?.Look(game);
            }

            return false;
        }
    }

    /// <summary>
    /// All talks of the original that lead somewhere else: to another map, a scene, a fight, another place, a night. Nothing that is said
    /// afterwards may be looked for among the texts of the talk, and the talk must be over. A fight is won in one case and lost in the other.
    /// </summary>
    [GameDataFact]
    public void EveryTextBelongsToWhoeverSaysIt()
    {
        string[] kinds = ["other map", "scene", "fight", "jump on the map", "night", "animation"];
        var all = Collect(HeadlessGame.LoadAssets().Resolve<IAssetManager>());
        var problems = new List<string>();
        int texts = 0;
        var missed = new HashSet<string>();
        var done = new HashSet<string>(); // For the same map it's a jump, for another one a journey, and one of them is enough
        foreach (var kind in kinds)
        {
            if (!all.TryGetValue((TriggerType.TalkTo, "talk, then " + kind), out var list))
                continue;

            // The same talk can be held on several maps
            foreach (var talk in list.GroupBy(x => (x.Set, x.Wanted, x.Topic)))
            {
                var set = HeadlessGame.LoadAssets().Resolve<IAssetManager>().LoadEventSet(talk.Key.Set);
                var candidates = talk.Select(x => WithRoute(set, x)).Where(x => x != null).Take(2)
                    .Concat(talk.Take(1).Select(x => x with { IsShortcut = true })).ToList();
                foreach (var combat in kind == "fight" ? new[] { CombatResult.Victory, CombatResult.PartyKilled } : [CombatResult.Victory])
                {
                    bool wasReached = false, isShortcut = false;
                    foreach (var candidate in candidates.Where(_ => !wasReached))
                    {
                        isShortcut = candidate.IsShortcut;
                        for (int attempt = 0; attempt < 2 && !wasReached; attempt++)
                        {
                            var listener = new Listener();
                            (string Problem, bool Reached) result;
                            try { result = Play(candidate, attempt, listener, combat); }
                            catch (Exception e) { result = (e.Message, false); }
                            wasReached = result.Reached;
                            texts += listener.Count;
                            problems.AddRange(listener.Missing.Append(result.Problem).Where(x => x != null).Select(x => $"{kind}: {candidate.Set} on {candidate.Map}: {x}"));
                        }
                    }

                    output.WriteLine($"{(!wasReached ? "NOT REACHED" : isShortcut ? "shortcut   " : "reached    ")} {kind,-16} {talk.Key.Set} {talk.Key.Topic} -> {talk.Key.Wanted} {(kind == "fight" ? combat : "")}");
                    if (wasReached)
                        done.Add($"{talk.Key.Set} {talk.Key.Topic} never comes to {talk.Key.Wanted}");
                    else
                        missed.Add($"{talk.Key.Set} {talk.Key.Topic} never comes to {talk.Key.Wanted}");
                }
            }
        }

        problems.AddRange(missed.Except(done));
        output.WriteLine($"{texts} texts");
        foreach (var problem in problems.Distinct())
            output.WriteLine("PROBLEM " + problem);
        Assert.True(texts > 150, $"{texts} texts");
        Assert.Empty(problems.Distinct());
    }

    [GameDataFact]
    public void TheGameGoesOnAfterEveryDeed()
    {
        var all = Collect(HeadlessGame.LoadAssets().Resolve<IAssetManager>());
        bool everything = Environment.GetEnvironmentVariable("ALBION_ALL_CHAINS") != null;
        var problems = new List<string>();
        var missed = new List<string>();
        foreach (var ((verb, kind), list) in all.OrderBy(x => x.Key.Kind).ThenBy(x => x.Key.Verb))
        {
            int played = 0, reached = 0;
            foreach (var candidate in list.OrderBy(x => x.Way.Count))
            {
                if (!everything && (reached >= 2 || played >= 6))
                    break;

                played++;
                (string problem, bool wasReached) result = default;
                for (int attempt = 0; attempt < (candidate.Verb == TriggerType.TalkTo ? 4 : 1) && !result.wasReached && result.problem == null; attempt++)
                {
                    try { result = Play(candidate, attempt); }
                    catch (Exception e) { result = ($"{candidate}: {e.Message}", false); }
                }

                if (result.wasReached)
                    reached++;
                else
                    missed.Add($"{kind}: {candidate.Map} {candidate.Verb} {candidate.X},{candidate.Y} person {candidate.Person} {candidate.Set} {candidate.Topic} for {candidate.Wanted}");
                if (result.problem != null)
                    problems.Add($"{kind}: {result.problem}");
            }

            output.WriteLine($"{kind,-34} {verb,-11} {list.Count,5} chains, {played,4} played, the event happened in {reached}");
        }

        foreach (var problem in problems)
            output.WriteLine("PROBLEM " + problem);
        if (everything)
            foreach (var x in missed)
                output.WriteLine("NOT REACHED " + x);
        Assert.Empty(problems);
    }
}
