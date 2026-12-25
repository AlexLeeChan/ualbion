using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Two extras of the 3D view: denser mist in the open, and what can be used stands out</summary>
[Collection(GameDataCollection.Name)]
public class DungeonExtrasTests
{
    readonly HeadlessGame _game = new(true);
    ISettings Settings => _game.Exchange.Resolve<ISettings>();
    IEnumerable<IComponent> Everything => ConversationPlayer.Descendants((IComponent)_game.Exchange.Resolve<ISceneManager>().ActiveScene)
        .Concat(ConversationPlayer.Descendants((IComponent)_game.Exchange.Resolve<IMapManager>())).Distinct();
    void NextStep() => _game.Exchange.Raise(new SlowClockEvent(), null);

    [GameDataTheory]
    [InlineData("Map.Jirinaar 45 44", true)]
    [InlineData("Map.Beloveno 30 30", true)]
    [InlineData("Map.Drinno 6 10", false)]
    [InlineData("Map.TorontoPart1 10 10", false)]
    public void TheMistIsOnlyDenserInTheOpen(string place, bool isOpen)
    {
        _game.Do("new_game " + place);
        DepthShading Look()
        {
            for (int i = 0; i < 20; i++) // The eyes need a moment
                _game.Exchange.Raise(new EngineUpdateEvent(0.1f), null);

            return ((PerspectiveCamera)_game.Exchange.Resolve<ICameraProvider>().Camera).Shading;
        }

        var before = Look();
        Assert.True(before.Factor > 0);
        V.Game.Graphics.DungeonFog.Write(Settings, true);
        var with = Look();
        Assert.Equal(before.Factor * (isOpen ? 2 : 1), with.Factor, 0.0001f);
        Assert.Equal(before with { Factor = with.Factor }, with); // Everything else as always, so people and things go with the walls
        V.Game.Graphics.DungeonFog.Write(Settings, false);
        Assert.Equal(before, Look());
    }

    [GameDataFact]
    public void WhatCanBeUsedStandsOut()
    {
        _game.Do("new_game Map.HunterClanCellar 14 6");
        _game.Run(0.2f);
        var data = (MapData3D)_game.Assets.LoadMap(Base.Map.HunterClanCellar);
        int Highlighted() => Everything.OfType<MapObject>().Count(x => x.IsHighlighted);
        MapSprite[] Seen(int x, int y)
        {
            var size = _game.Exchange.Resolve<IMapManager>().Current.TileSize;
            return Everything.OfType<MapObject>().Where(t => (int)(t.InitialPosition.X / size.X) == x && (int)(t.InitialPosition.Z / size.Z) == y)
                .SelectMany(ConversationPlayer.Descendants).OfType<MapSprite>().ToArray();
        }

        bool Shines(int x, int y)
        {
            var seen = Seen(x, y);
            Assert.NotEmpty(seen);
            return seen.All(s => (s.Flags & SpriteFlags.Highlight) != 0);
        }

        var fields = Everything.OfType<UsableFields>().Single();
        Assert.Equal(0, Highlighted());

        V.Game.Graphics.HighlightInteractableTiles.Write(Settings, true); // While one is there
        NextStep();
        Assert.True(Shines(11, 3));
        Assert.True(Highlighted() > 50);
        const TriggerTypes any = TriggerTypes.Examine | TriggerTypes.Manipulate | TriggerTypes.TalkTo | TriggerTypes.UseItem | TriggerTypes.Take;
        for (int y = 1; y < data.Height; y++)
            for (int x = 1; x < data.Width; x++)
                if (data.GetZone(x, y) is not { Node: not null } zone || (zone.Trigger & any) == 0)
                    Assert.False(fields.Contains(x, y), $"{x} {y}");

        // Whatever has been used up doesn't any more
        var chain = data.GetZone(11, 3).Chain;
        _game.Exchange.Raise(new EventChainOffEvent(SwitchOperation.Set, (byte)chain, Base.Map.HunterClanCellar), null);
        NextStep();
        Assert.False(fields.Contains(11, 3));
        Assert.False(Shines(11, 3));
        Assert.True(Highlighted() > 0);

        V.Game.Graphics.HighlightInteractableTiles.Write(Settings, false);
        NextStep();
        Assert.Equal(0, Highlighted());
        Assert.Empty(_game.Observer.Errors);
    }

    /// <summary>Whole halls have a description. There the floor stays as it is, a door or a lever doesn't</summary>
    [GameDataFact]
    public void AnEmptyHallDoesNotShine()
    {
        _game.Do("new_game Map.Kenget4 12 14");
        V.Game.Graphics.HighlightInteractableTiles.Write(Settings, true);
        NextStep();
        var data = (MapData3D)_game.Assets.LoadMap(Base.Map.Kenget4);
        var fields = Everything.OfType<UsableFields>().Single();
        int shining = Enumerable.Range(0, data.Width * data.Height).Count(i => fields.Contains(i % data.Width, i / data.Width));
        Assert.False(fields.Contains(7, 3));
        Assert.InRange(shining, 10, 60); // Out of 224 fields with an event
    }
}
