using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.Ids;
using UAlbion.Game;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>What an event chain is told about itself: its texts, its place, the thing that was used</summary>
[Collection(GameDataCollection.Name)]
public class EventContextTests
{
    sealed class MarkEvent : Event { }
    sealed class Listener : Component
    {
        public List<StringSetId> Texts { get; } = [];
        public Listener() => On<MarkEvent>(_ => Texts.Add(((EventContext)Context).EventSet.StringSetId));
    }

    static void Start(HeadlessGame game, StringSetId texts, params IEvent[] events)
    {
        var nodes = new EventNode[events.Length];
        for (int i = 0; i < nodes.Length; i++)
            nodes[i] = new EventNode((ushort)i, events[i]);
        for (int i = 1; i < nodes.Length; i++)
            nodes[i - 1].Next = nodes[i];
        game.Exchange.RaiseA(new TriggerChainEvent(new TestEventSet(texts, nodes), 0, new EventSource(texts, UAlbion.Formats.Assets.Maps.TriggerType.Default)), null);
    }

    /// <summary>Two chains wait at the same time. Each one goes on with its own texts, in whatever order they end</summary>
    [GameDataTheory]
    [InlineData(0.2f, 0.6f)]
    [InlineData(0.6f, 0.2f)]
    public void EveryChainKeepsItsOwnTexts(float first, float second)
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        var listener = new Listener();
        game.Exchange.Attach(listener);
        StringSetId a = ((MapId)Base.Map.Jirinaar).ToMapText(), b = ((EventSetId)Base.EventSet.FestivalTime).ToEventText();
        Start(game, a, new WallClockTimerEvent(first), new MarkEvent());
        Start(game, b, new WallClockTimerEvent(second), new MarkEvent());
        game.Run(1);
        Assert.Equal(first < second ? [a, b] : new[] { b, a }, listener.Texts);
    }
}
