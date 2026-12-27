using System.Linq;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Game;
using UAlbion.Game.Entities.Map2D;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Changes that reach over the edge of a map. Works with the real maps.</summary>
[Collection(GameDataCollection.Name)]
public class MapEdgeTests
{
    static MapTile[] Tiles(HeadlessGame game) => ((MapData2D)game.Exchange.Resolve<IMapManager>().Current.MapData).Tiles;

    /// <summary>The ground behind this door in the house of the hunters would lie two rows below the map</summary>
    [GameDataFact]
    public void ADoorAtTheEdgeOpens()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.HunterClan 60 70");
        game.Run(0.5f);
        var before = Tiles(game).ToArray();
        game.Exchange.Raise(new TriggerMapTileEvent(TriggerType.Manipulate, 69, 74), null);
        game.Run(0.5f);
        Assert.NotEqual(before, Tiles(game));
        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>A block that is too wide for its place doesn't go on at the other side of the map</summary>
    [GameDataTheory]
    [InlineData("BlockHard 691")] // Three squares wide and four high, a door of the Toronto
    [InlineData("Overlay 1")]
    public void NothingGoesOnAtTheOtherSide(string change)
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        var map = (MapData2D)game.Exchange.Resolve<IMapManager>().Current.MapData;
        var before = Tiles(game).ToArray();
        game.Do($"change_icon {map.Width - 1} {map.Height - 2} AbsTemp {change} Overlay");
        game.Do($"change_icon 0 40 AbsTemp {change} Overlay"); // The column that doesn't exist

        var changed = Enumerable.Range(0, before.Length).Where(i => !Equals(before[i], Tiles(game)[i])).Select(i => (X: i % map.Width, Y: i / map.Width)).ToList();
        Assert.All(changed, x => Assert.True(x.Y >= 40 && (x.X == map.Width - 1 && x.Y >= map.Height - 2 || x.X is > 0 and < 5 && x.Y is >= 40 and < 46), $"{x}"));
        Assert.Empty(game.Observer.Errors);
    }
}
