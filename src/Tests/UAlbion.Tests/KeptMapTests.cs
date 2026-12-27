using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Core.Veldrid.Etm;
using UAlbion.Core.Visual;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Scenes;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Putting the pictures of a dungeon together takes half a second with the HD ones. It used to happen every time the backpack was closed</summary>
[Collection(GameDataCollection.Name)]
public class KeptMapTests
{
    sealed class CountingManager : ServiceComponent<IEtmManager>, IEtmManager
    {
        readonly EtmManager _real = new(); // Not attached: nothing reaches a graphics card
        public List<IExtrudedTilemap> Built { get; } = [];
        public HashSet<IExtrudedTilemap> Shown { get; } = [];

        public IExtrudedTilemap CreateTilemap(TilemapRequest request)
        {
            var result = _real.CreateTilemap(request);
            Built.Add(result);
            Shown.Add(result);
            return result;
        }

        public void HideTilemap(IExtrudedTilemap tilemap) => Shown.Remove(tilemap);
        public void ShowTilemap(IExtrudedTilemap tilemap) => Shown.Add(tilemap);
    }

    [GameDataFact]
    public void TheMapIsKeptBehindOtherScreens()
    {
        var game = new HeadlessGame(true);
        var manager = new CountingManager();
        game.Exchange.Attach(manager);
        game.Do("new_game Map.Jirinaar 45 54");
        game.Run(0.5f);
        var map = Assert.Single(manager.Built);
        Assert.Equal(manager.Built, manager.Shown);
        var walls = ((ExtrudedTilemap)map).DayWalls;
        int version = walls.Version;

        for (int i = 0; i < 3; i++)
        {
            game.Exchange.Raise(new InventoryOpenEvent(Base.PartyMember.Tom), null);
            game.Run(0.2f);
            Assert.Equal(SceneId.Inventory, game.Scene);
            Assert.Empty(manager.Shown);
            game.Exchange.Raise(new InventoryCloseEvent(), null);
            game.Run(0.2f);
            Assert.Equal(SceneId.World3D, game.Scene);
            Assert.Equal(manager.Built, manager.Shown);
        }

        Assert.Single(manager.Built);
        Assert.Equal(version, walls.Version); // Not one pixel was drawn again

        // Another map is another matter, also the same one from a saved game
        game.Do("teleport Map.TorontoPart3 60 20 South");
        game.Run(0.5f);
        Assert.Equal(2, manager.Built.Count);
        Assert.Same(manager.Built[1], manager.Shown.Single());
        game.Do("new_game Map.TorontoPart3 60 20");
        game.Run(0.5f);
        Assert.Equal(3, manager.Built.Count);
        Assert.Same(manager.Built[2], manager.Shown.Single());
    }
}
