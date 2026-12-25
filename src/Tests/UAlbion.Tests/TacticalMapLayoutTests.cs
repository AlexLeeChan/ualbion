using System.Linq;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Combat;
using UAlbion.Game.Gui.Controls;
using Xunit;
using static UAlbion.Base.MonsterSheet;

namespace UAlbion.Tests;

[Collection(GameDataCollection.Name)]
public class TacticalMapLayoutTests
{
    /// <summary>
    /// Everything in a square of the tactical map begins in its corner in the original (Draw_tactical_icons): the figure, the frame, the
    /// sign of the order and the star with the damage. Here they once lay two pixels further to the right and further down.
    /// </summary>
    [GameDataFact]
    public void WhatIsInASquareBeginsInItsCornerTest()
    {
        var fight = new TestFight();
        fight.Start((Skrinn1, 12));
        fight.Game.Exchange.Raise(new CombatSquaresEvent(1u << 19 | 1u << 25, 0), null);
        for (int i = 0; i < 20; i++) // Until the figures are there and the frames shine
            fight.Game.Run(0.05f);

        var map = new CombatDialog(1, fight.Battle);
        fight.Game.Exchange.Attach(map);
        fight.Game.Run(0.05f);
        var manager = fight.Game.Exchange.Resolve<ILayoutManager>();
        var tiles = manager.GetLayout().DepthFirstSearch(x => x.Element is VisualCombatTile).ToList();
        Assert.NotEmpty(tiles);

        int things = 0;
        foreach (var tile in tiles)
        {
            foreach (var layers in tile.DepthFirstSearch(x => x.Element is LayerStacker))
            {
                Assert.Equal((tile.Extents.X, tile.Extents.Y), (layers.Extents.X, layers.Extents.Y));
                foreach (var thing in layers.Children)
                {
                    Assert.Equal((tile.Extents.X, tile.Extents.Y), (thing.Extents.X, thing.Extents.Y));
                    things++;
                }
            }
        }

        Assert.True(things >= tiles.Count, $"{things} things in {tiles.Count} squares");
    }
}
