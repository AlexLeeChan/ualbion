using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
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

    static IEnumerable<(AssetId Source, IEvent Event)> EnumerateEvents(IAssetManager assets)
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
            var working = found.Where(HandlerScanner.DoesSomething).ToList();
            _output.WriteLine($"{count,6} {type.Name,-32} {string.Join(", ", working.Select(x => $"{x.DeclaringType?.Name}.{x.Name}").Distinct())}");
            if (working.Count == 0 && !Exceptions.ContainsKey(type))
                problems.Add($"{type.Name}: {(found.Count == 0 ? "no handler" : "the handler does nothing")}, used {count} times, e.g. \"{example.Event}\" in {example.Source}");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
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
        Assert.False(HandlerScanner.DoesSomething(Assert.Single(handlers[typeof(QueryScriptDebugModeEvent)])));
        Assert.True(HandlerScanner.DoesSomething(Assert.Single(handlers[typeof(WipeEvent)])));
        Assert.Empty(handlers[typeof(TrapEvent)]);
    }

    class StubComponent : Component
    {
        int _count;
        public StubComponent()
        {
            On<SignalEvent>(e => Info($"Not implemented: {e} {_count}"));
            OnAsync<SpinnerEvent>(_ => AlbionTask.CompletedTask);
            OnQuery<QueryScriptDebugModeEvent, bool>(_ => false);
            On<WipeEvent>(e => _count += e.Value);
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
            .Distinct()
            .Order()
            .ToList();

        Assert.Equal(19, used.Count);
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
        public ActionWatcher() => On<TriggerChainEvent>(e =>
        {
            if (e.Action == null)
                return;
            Types.Add(e.Action.Type);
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
        [ActionType.DialogueLine] = game => Talk(game, Base.NpcSheet.Konny, BlockId.AskToJoin), // She asks something first
        [ActionType.AskToJoin] = game => Talk(game, Base.NpcSheet.Konny, BlockId.AskToJoin),
        [ActionType.AskToLeave] = game =>
        {
            game.Do("add_party_member PartyMember.Drirr");
            Speak(game, Tom, PlayerLanguages.Iskai);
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
