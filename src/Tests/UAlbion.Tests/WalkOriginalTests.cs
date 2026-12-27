using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// Three walks past obstacles, recorded in the original (DOSBox) from saved games without people and events: the same keys, each held until the
/// party couldn't get any further, lead to the same squares. Map 113 and 111 have large figures, map 200 small ones.
/// </summary>
[Collection(GameDataCollection.Name)]
public class WalkOriginalTests
{
    static readonly Dictionary<string, (int X, int Y)> Keys = new() { ["left"] = (-1, 0), ["right"] = (1, 0), ["up"] = (0, -1), ["down"] = (0, 1) };

    [GameDataTheory]
    [InlineData("Map.JirinaarTownHall 73 23", "left 71 24, down 69 40, right 69 40, up 74 20, left+up 63 13, down 63 15, right+down 85 35, up 85 25, left 71 25, down+left 44 40, right 69 40")]
    [InlineData("Map.HunterClan 24 64", "right 24 64, up 24 64, left 24 64, down 24 64, right+up 24 64, down+right 31 71, left 24 67, up 24 67, right+down 31 71, up+left 24 67, down 25 68")]
    [InlineData("Map.Nakiridaani 110 222", "up 111 221, right 120 219, down 119 220, left 88 220, up+right 98 208, left 82 206, down+left 77 214, right 122 210, up+left 91 185, down 91 208, right+up 105 194")]
    public void SameStopsTest(string start, string legs)
    {
        var map = start.Split(' ')[0];
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 33 77");
        for (int i = 0; i < 96; i++)
            game.Do($"modify_npc_off Set {i} {map}");
        for (int i = 0; i < 250; i++)
            game.Do($"chain_off Set {i} {map}");
        game.Do($"teleport {start} South");

        foreach (var leg in legs.Split(", "))
        {
            var parts = leg.Split(' ');
            var direction = parts[0].Split('+').Select(x => Keys[x]).Aggregate((a, b) => (a.X + b.X, a.Y + b.Y));
            var before = (-1, -1);
            for (int i = 0; Position(game) != before; i++) // A second in the same place is the end
            {
                Assert.True(i < 60, $"{leg} never ends");
                before = Position(game);
                for (int frame = 0; frame < 30; frame++)
                {
                    game.Exchange.Raise(new PartyMoveEvent(direction.X, direction.Y), null);
                    game.Run(1 / 30f);
                }
            }

            Assert.Equal((leg, (int.Parse(parts[1]), int.Parse(parts[2]))), (leg, Position(game)));
        }
    }

    static (int, int) Position(HeadlessGame game) => game.Exchange.Resolve<IMapManager>().Current.PartyPosition;
}
