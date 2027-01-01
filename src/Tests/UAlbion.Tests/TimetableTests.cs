using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// People with a daily plan come to every square of it, and only when it is time. Otherwise a party that arrives in the ten minutes of the morning in which
/// Joe stands beside the bed is locked in for good in the sickbay of the Toronto
/// </summary>
[Collection(GameDataCollection.Name)]
public class TimetableTests
{
    static readonly MapId Ship = Base.Map.TorontoDiscoveryWithJoe;
    const int Joe = 0, Arrival = 0, DoorIsShut = 2, DoorOpens = 4, JoeJoins = 7; // Person and event chains of this map

    static HeadlessGame Begin()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Finish(() => game.State.CanSave, "the beginning");
        game.Observer.Errors.Clear();
        return game;
    }

    static void Raise(HeadlessGame game, string text) => game.Exchange.Raise(Event.Parse(text, out var error) ?? throw new FormatException(error), null);

    static void SetTime(HeadlessGame game, string time) =>
        game.Exchange.Raise(new SetTimeEvent { Time = game.State.Time.Date + TimeSpan.Parse(time) }, null);

    /// <param name="frame">How long every picture takes, in seconds</param>
    static bool PlayUntil(HeadlessGame game, Func<bool> isDone, float seconds, float frame = 1 / 30.0f)
    {
        for (float t = 0; t < seconds && !isDone(); t += frame)
        {
            game.Exchange.Raise(new BeginFrameEvent(), null);
            game.Exchange.Raise(new EngineUpdateEvent(frame), null);
            game.Exchange.Raise(new LayoutEvent(), null);
            game.Exchange.FlushQueuedEvents();
            game.Exchange.Raise(new DismissMessageEvent(), null);
        }

        return isDone();
    }

    static HeadlessGame WakeUp(string arrival)
    {
        var game = Begin();
        SetTime(game, arrival);
        Raise(game, $"teleport {Ship} 22 9 North 255 0");
        Assert.Equal(Ship, game.Exchange.Resolve<IMapManager>().Current.MapId);
        game.Run(1);
        Assert.True(PlayUntil(game, () => game.State.CanSave, 60));
        return game;
    }

    static IEnumerable<int> ChainsOff(HeadlessGame game) => new[] { Arrival, DoorIsShut, DoorOpens, JoeJoins }.Where(x => game.State.IsChainDisabled(Ship, (ushort)x));
    static List<string> Changes(HeadlessGame game) => game.State.PermanentMapChanges.Where(x => x.MapId == Ship).Select(x => $"{x.X},{x.Y} {x.ChangeType} {x.Layers} {x.Value}").Order().ToList();
    static (int, int) Party(HeadlessGame game) => game.Exchange.Resolve<IMapManager>().Current.PartyPosition;

    // From the bed through the door
    static void WalkToTheCorridor(HeadlessGame game)
    {
        Raise(game, $"teleport {Ship} 34 13 South 255 0");
        for (int i = 0; i < 200 && Party(game).Item2 < 20; i++)
        {
            Raise(game, "party_move 0 1");
            game.Run(1 / 30.0f);
            Raise(game, "dismiss_message");
        }
    }

    [GameDataTheory]
    [InlineData("07:29")]
    [InlineData("07:31")]
    [InlineData("07:34")]
    [InlineData("07:43")]
    [InlineData("12:00")]
    [InlineData("23:10")]
    public void JoeComesInTheMorningWheneverThePartyArrives(string arrival)
    {
        var game = WakeUp(arrival);
        Assert.Equal(["Tom"], game.Members);
        Assert.Equal([Arrival], ChainsOff(game));
        Assert.False(game.State.IsNpcDisabled(Ship, Joe));
        WalkToTheCorridor(game);
        Assert.InRange(Party(game).Item2, 13, 16);

        SetTime(game, "07:20");
        Assert.True(PlayUntil(game, () => game.Members.Contains("Joe") && game.State.CanSave, 60));
        Assert.Equal([Arrival, DoorIsShut, DoorOpens, JoeJoins], ChainsOff(game));
        WalkToTheCorridor(game);
        Assert.Equal((34, 20), Party(game));
        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>However slow the PC is, he comes through the door. A step takes 0.4 seconds there</summary>
    [GameDataTheory]
    [InlineData(0.004f)]
    [InlineData(0.1f)]
    [InlineData(0.5f)]
    [InlineData(1.7f)]
    [InlineData(4)]
    public void NobodySkipsASquareBecausePicturesTakeLong(float frame)
    {
        var game = WakeUp("12:00");
        var squares = new List<(int, int)>();
        game.Exchange.Attach(new AdHocComponent("squares", x => x.On<NpcEnteredTileEvent>(e => squares.Add((e.X, e.Y)))));
        SetTime(game, "07:20:01.3"); // Otherwise some pictures fall exactly on the moment of a step
        Assert.True(PlayUntil(game, () => game.Members.Contains("Joe"), 5000 * frame, frame));

        // All squares of his plan. On 34,17, where he turns, only for a moment: there he already opens the door
        Assert.Equal([(31, 17), (32, 17), (33, 17), (34, 17), (34, 16), (34, 15), (34, 14), (34, 13), (34, 12), (33, 12)], squares.Take(10)); // Then the scene leads him
        Assert.Equal([Arrival, DoorIsShut, DoorOpens, JoeJoins], ChainsOff(game));
    }

    /// <summary>Two of them come to a corner in the same moment, and with the first one a talk begins. The second one is there all the same when it is over, and nobody twice</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATalkDoesNotTakeTheSquareFromTheOthers(bool isTalking)
    {
        var game = WakeUp("12:00");
        var map = (MapData2D)game.Exchange.Resolve<IMapManager>().Current.MapData;
        int second = Enumerable.Range(1, map.Npcs.Count - 1).First(i => map.Npcs[i] is { Id.IsNone: false } && game.State.Npcs[i] is { Id.IsNone: false } && !game.State.IsNpcDisabled(Ship, (byte)i));
        map.Npcs[second].Waypoints = map.Npcs[Joe].Waypoints;
        map.Npcs[second].Flags |= MapNpcFlags.MoveA2;
        game.State.Npcs[second].MovementType = NpcMovement.Waypoints;

        // Something happens when somebody comes to Joe. But they have come in the same moment, as in the original, where the marks of all are taken away only once
        var joe = game.State.Npcs[Joe];
        int entry = map.GetFirstNode(JoeJoins); // A chain that isn't switched off
        var events = Enumerable.Repeat<IEvent>(new GameUpdateEvent(1), entry + 1).ToArray();
        (joe.EventSet, joe.EventIndex, joe.Triggers) = (Chain(game, events).EventSet, (ushort)entry, joe.Triggers | TriggerTypes.Npc);
        var squares = new List<(int Who, int X, int Y)>();
        int meetings = 0;
        game.Exchange.Attach(new AdHocComponent("squares", x =>
        {
            x.On<TriggerChainEvent>(e => { if (e.EventSet == joe.EventSet) meetings++; });
            x.On<NpcEnteredTileEvent>(e =>
            {
                squares.Add((e.NpcNum, e.X, e.Y));
                if (isTalking && e is { NpcNum: Joe, X: 34, Y: 17 })
                    game.Exchange.RaiseA(Chain(game, new WallClockTimerEvent(0.5f)), null);
            });
        }));
        SetTime(game, "07:20:01.3");
        Assert.True(PlayUntil(game, () => game.Members.Contains("Joe"), 60));
        (int, int)[] way = [(31, 17), (32, 17), (33, 17), (34, 17), (34, 16), (34, 15), (34, 14), (34, 13), (34, 12)];
        foreach (int who in new[] { Joe, second })
            Assert.Equal(way, squares.Where(x => x.Who == who).Select(x => (x.X, x.Y)).Take(way.Length));
        Assert.Equal(0, meetings);
    }

    /// <summary>After a rest nobody runs through everything he would have done</summary>
    [GameDataFact]
    public void AfterAJumpOfTheClockEverybodyTakesOneStep()
    {
        var game = WakeUp("12:00");
        var squares = new List<(int, int)>();
        SetTime(game, "06:00");
        game.Run(0.1f);
        game.Exchange.Attach(new AdHocComponent("squares", x => x.On<NpcEnteredTileEvent>(e => squares.Add((e.X, e.Y)))));
        SetTime(game, "07:20");
        game.Run(0.1f);
        Assert.Equal([(31, 17)], squares);
        SetTime(game, "06:00");
        game.Run(0.1f);
        Assert.Equal([(31, 17), (63, 21)], squares);
        Assert.Equal([Arrival], ChainsOff(game));

        // And those who walk about as they like
        Raise(game, "teleport Map.Jirinaar 60 60 North 255 0");
        game.Run(1);
        var people = Enumerable.Range(0, game.State.Npcs.Count).Select(i => game.State.Npcs[i]).Where(x => x is { MovementType: NpcMovement.RandomWander, Id.IsNone: false }).ToList();
        Assert.NotEmpty(people);
        var before = people.Select(x => (x.MoveToX, x.MoveToY)).ToList();
        game.Exchange.Raise(new SetTimeEvent { Time = game.State.Time.AddHours(8) }, null);
        game.Exchange.Raise(new FastClockEvent(1), null);
        Assert.All(people.Zip(before), x => Assert.True(Math.Abs(x.First.MoveToX - x.Second.MoveToX) <= 1 && Math.Abs(x.First.MoveToY - x.Second.MoveToY) <= 1));
    }

    [GameDataTheory]
    [InlineData(0.02f, 0.02f)]
    [InlineData(0.05f, 0.05f)]
    [InlineData(5, 4 / 60.0f)]
    public void AfterALongPictureTheClockGoesOnAsFarAsThoseWhoWalk(float frame, float counted)
    {
        var game = WakeUp("12:00");
        var time = game.State.Time;
        game.Exchange.Raise(new EngineUpdateEvent(frame), null);
        Assert.Equal(counted * 187.5, (game.State.Time - time).TotalSeconds, 0.1);
    }

    static TriggerChainEvent Chain(HeadlessGame game, params IEvent[] events)
    {
        var map = game.Exchange.Resolve<IMapManager>().Current.MapId;
        var nodes = events.Select((x, i) => new EventNode((ushort)i, x)).ToArray();
        for (int i = 0; i < nodes.Length - 1; i++) nodes[i].Next = nodes[i + 1];
        return new TriggerChainEvent(new ScriptEventSet(new ScriptId(AssetType.Script, 1), map.ToMapText(), nodes), 0, new EventSource(map, TriggerType.Default));
    }

    /// <summary>Somebody comes to a square in the middle of a scene, and what happens there is a scene as well. The original plays it at once and then goes on with the first one</summary>
    [GameDataTheory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(30)] // With the last tick of the first one
    public void ASceneInTheMiddleOfAScene(int tick)
    {
        var game = WakeUp("12:00");
        int ticks = 0, first = 0, second = 0, begin = 0;
        game.Exchange.Attach(new AdHocComponent("ticks", x => x.On<FastClockEvent>(_ =>
        {
            if (++ticks != tick)
                return;

            begin = ticks;
            var inner = game.Exchange.RaiseA(Chain(game, new GameUpdateEvent(4), new GameUpdateEvent(4)), null);
            inner.OnCompleted(() => second = ticks);
        })));

        game.Exchange.Raise(new StopClockEvent(), null);
        var outer = game.Exchange.RaiseA(Chain(game, new GameUpdateEvent(10)), null);
        outer.OnCompleted(() => first = ticks);
        Assert.True(PlayUntil(game, () => first > 0, 10));
        Assert.Equal(begin + 24, second); // 8 rounds of 3 ticks
        Assert.Equal(54, first);
        Assert.False(game.Exchange.Resolve<IClock>().IsRunning);
        Assert.True(game.State.CanSave);
    }

    /// <summary>With the last tick of a scene somebody begins to talk. The clock stands still then, and the first scene doesn't go on beneath the text</summary>
    [GameDataFact]
    public void ATalkWithTheLastTickOfAScene()
    {
        var game = WakeUp("12:00");
        int ticks = 0;
        var over = new List<string>();
        game.Exchange.Attach(new AdHocComponent("ticks", x => x.On<FastClockEvent>(_ =>
        {
            if (++ticks == 30)
                game.Exchange.RaiseA(Chain(game, new WallClockTimerEvent(0.5f)), null).OnCompleted(() => over.Add("talk"));
        })));

        game.Exchange.Raise(new StopClockEvent(), null);
        game.Exchange.RaiseA(Chain(game, new GameUpdateEvent(10)), null).OnCompleted(() => over.Add("scene"));
        Assert.True(PlayUntil(game, () => over.Count == 2, 10));
        Assert.Equal(["talk", "scene"], over);
        Assert.Equal(30, ticks);
    }

    /// <summary>What an older version has left behind: Joe is with Tom, and the door is shut for good</summary>
    [GameDataFact]
    public void TheDoorIsOpenInOlderSavedGames()
    {
        var asItShouldBe = WakeUp("12:00");
        SetTime(asItShouldBe, "07:20");
        Assert.True(PlayUntil(asItShouldBe, () => asItShouldBe.Members.Contains("Joe"), 60));
        Assert.Equal(4, Changes(asItShouldBe).Count);

        var game = WakeUp("12:00");
        game.Do($"chain_off Set {JoeJoins}");
        game.Do($"modify_npc_off Set {Joe}");
        WalkToTheCorridor(game);
        Assert.InRange(Party(game).Item2, 13, 16);

        for (int i = 0; i < 2; i++) // Loaded, saved and loaded again
        {
            PartyRulesTests.WithSavedGame(game, () => game.Do($"load_game {PartyRulesTests.SaveSlot}"));
            Assert.Equal([Arrival, DoorIsShut, DoorOpens, JoeJoins], ChainsOff(game));
            Assert.Equal(Changes(asItShouldBe), Changes(game));
        }

        WalkToTheCorridor(game);
        Assert.Equal((34, 20), Party(game));
    }

    [GameDataTheory]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, false, false)] // Joe hasn't come yet
    [InlineData(false, true, false, false)]
    [InlineData(true, true, true, false)] // He has come through the door
    public void OnlyThoseWhoAreLockedInAreHelped(bool hasJoined, bool isGone, bool isOpen, bool isHelped)
    {
        var game = Begin();
        SavedGame build(bool isOurs)
        {
            var save = new SavedGame { MapId = Ship, IsFlagPlaceKnown = isOurs };
            save.SetChainDisabled(Ship, JoeJoins, hasJoined);
            save.SetNpcDisabled(Ship, Joe, isGone);
            save.SetChainDisabled(Ship, DoorIsShut, isOpen);
            save.SetChainDisabled(Ship, DoorOpens, isOpen);
            return save;
        }

        var ours = build(true);
        Assert.Equal(isHelped, SickbayDoorRepair.Repair(ours, game.Assets) != null);
        Assert.Equal(isHelped ? 4 : 0, ours.PermanentMapChanges.Count);
        Assert.Null(SickbayDoorRepair.Repair(ours, game.Assets)); // Once is enough

        var unknown = build(false); // Can be from the original
        Assert.Null(SickbayDoorRepair.Repair(unknown, game.Assets));
        Assert.Empty(unknown.PermanentMapChanges);
    }
}
