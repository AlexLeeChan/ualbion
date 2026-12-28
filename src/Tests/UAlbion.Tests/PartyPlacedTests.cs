using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>A text that comes at once after an arrival stops the clock. The party stands in its place all the same, and looks where it should</summary>
[Collection(GameDataCollection.Name)]
public class PartyPlacedTests
{
    static List<(string Name, Vector3 Place, int Frame)> Party(HeadlessGame game) => SceneEdgeAudit.Everybody(game)
        .Where(x => !x.Name.StartsWith("npc", StringComparison.Ordinal))
        .Select(x => (x.Name, x.Sprite.TilePosition, x.Sprite.Frame))
        .OrderBy(x => x.Name, StringComparer.Ordinal)
        .ToList();

    static HeadlessGame Play(string start)
    {
        var game = new HeadlessGame(true);
        game.Do($"new_game {start}");
        game.Do("add_party_member PartyMember.Drirr 0 0");
        game.Run(0.5f);
        game.Exchange.Raise(new DismissMessageEvent(), null);
        game.Run(0.5f);
        return game;
    }

    // Do waits until everything is over and clicks the texts away
    static void Raise(HeadlessGame game, string text)
    {
        game.Exchange.Raise(Event.Parse(text, out _), null);
        game.Exchange.FlushQueuedEvents();
    }

    static bool IsRunning(HeadlessGame game) => game.Exchange.Resolve<IClock>().IsRunning;

    /// <summary>302: somebody speaks as soon as the party is on board of the ship</summary>
    [GameDataFact]
    public void ThePartyIsThereWhileTheFirstTextStands()
    {
        var game = Play("Map.TorontoArrival 30 30");
        Raise(game, "teleport Map.TorontoArrival 13 8 South 255 0");
        Assert.False(IsRunning(game));
        var arrived = Party(game);
        Assert.Equal(2, arrived.Count);
        Assert.All(arrived, x => Assert.True(Math.Abs(x.Place.X - 13) <= 2 && Math.Abs(x.Place.Y - 8) <= 2, $"{x}"));

        for (int i = 0; i < 20 && !IsRunning(game); i++)
        {
            game.Exchange.Raise(new DismissMessageEvent(), null);
            game.Run(0.1f);
        }

        Assert.True(IsRunning(game));
        Assert.Equal(arrived, Party(game));
    }

    /// <summary>Large and small figures: a jump, a turn and another leader while the clock stands</summary>
    [GameDataTheory]
    [InlineData("Map.TorontoArrival 30 30")]
    [InlineData("Map.Umajo4 60 80")]
    public void ThePartyFollowsWithoutTheClock(string start)
    {
        var game = Play(start);
        Assert.Equal(2, Party(game).Count);
        foreach (var (order, isSeen) in new[] { ("party_jump 40 41", true), ("party_turn North", true), ("party_turn South", true), ("set_party_leader PartyMember.Drirr", false), ("party_jump 20 60", true) })
        {
            var before = Party(game);
            Raise(game, "stop_clock");
            Raise(game, order);
            var at = Party(game);
            if (isSeen) // Somebody else in front looks the same from here
                Assert.NotEqual(before, at);

            Raise(game, "start_clock");
            game.Run(0.2f);
            Assert.Equal(at, Party(game));
        }

        // And they walk
        Raise(game, "noclip");
        var from = Party(game).Single(x => x.Name.EndsWith("Drirr", StringComparison.Ordinal)).Place;
        for (int i = 0; i < 30; i++)
        {
            Raise(game, "party_move 1 0");
            game.Run(1 / 30.0f);
        }

        var to = Party(game).Single(x => x.Name.EndsWith("Drirr", StringComparison.Ordinal)).Place;
        Assert.InRange(to.X - from.X, 1, 10);
        Assert.Equal(from.Y, to.Y, 0.01f);
    }
}
