using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>How fast scenes go that are led by scripts</summary>
[Collection(GameDataCollection.Name)]
public class ScenePaceTests
{
    /// <summary>A round of "update" is a picture of the original, 3/60 s</summary>
    [GameDataFact]
    public void PaceOfScenesTest()
    {
        var (game, _) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        game.Exchange.Raise(new StopClockEvent(), null);
        Assert.Equal(5.0f, SoundTestGame.Measure(game, "update 100", 10), 0.15f);
        Assert.Equal(2.0f, SoundTestGame.Measure(game, "pause 120", 10), 0.15f);
    }

    /// <summary>Those whom a script leads need 4 rounds for a square with large figures, 8 with small ones, and nothing gets lost at corners</summary>
    [GameDataTheory]
    [InlineData("Map.TorontoBegin 31 76", 4)]
    [InlineData("Map.201 125 104", 8)]
    public void WalkingInScenesTest(string place, int rounds)
    {
        var (game, _) = SoundTestGame.Start(place);
        game.Exchange.Raise(new StopClockEvent(), null);
        var map = game.Exchange.Resolve<IMapManager>().Current;
        var start = map.PartyPosition;
        int npc = Enumerable.Range(0, game.State.Npcs.Count).First(i => !game.State.Npcs[i].Id.IsNone && game.State.Npcs[i].X > 3 && game.State.Npcs[i].Y > 3);
        var state = game.State.Npcs[npc];
        var npcStart = state.HasTarget ? (X: (int)state.MoveToX, Y: (int)state.MoveToY) : (X: (int)state.X, Y: (int)state.Y); // May be on his way

        // Straight through everything, with corners and a turn on the heel
        (int X, int Y)[] way = [(0, 1), (0, 1), (1, 0), (0, -1), (-1, 0), (1, 0), (1, 0)];
        var nodes = new List<IEvent> { new NpcLockEvent((byte)npc) };
        foreach (var (x, y) in way)
            nodes.AddRange([new PartyMoveEvent(x, y), new NpcMoveEvent((byte)npc, x, y), new GameUpdateEvent(rounds)]);

        var events = new EventNode[nodes.Count];
        for (ushort i = 0; i < events.Length; i++) events[i] = new EventNode(i, nodes[i]);
        for (int i = 0; i < events.Length - 1; i++) events[i].Next = events[i + 1];
        var set = new ScriptEventSet(new ScriptId(AssetType.Script, 1), map.MapId.ToMapText(), events);
        var task = game.Exchange.RaiseA(new TriggerChainEvent(set, 0, new EventSource(map.MapId, TriggerType.Default)), null);

        float time = 0;
        for (; !task.IsCompleted && time < 20; time += 1 / 30.0f)
            game.Run(1 / 31.0f);

        Assert.Equal(way.Length * rounds / 20.0f, time, 0.2f);
        var sum = (X: way.Sum(x => x.X), Y: way.Sum(x => x.Y));
        Assert.Equal((start.X + sum.X, start.Y + sum.Y), map.PartyPosition);
        Assert.Equal((npcStart.X + sum.X, npcStart.Y + sum.Y), (state.X, state.Y));
        Assert.False(state.HasTarget);
    }
}
