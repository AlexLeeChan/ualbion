using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Core.Visual;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The small map in the corner of the 3D view. It isn't in the original</summary>
[Collection(GameDataCollection.Name)]
public class MinimapTests
{
    readonly HeadlessGame _game = new(true);
    void Raise(IEvent e) => _game.Exchange.Raise(e, null);
    void Set(bool isOn) => V.Game.Graphics.Minimap.Write(_game.Exchange.Resolve<ISettings>(), isOn);

    /// <summary>What is sent to the card. Searched among everything that is attached, wherever it belongs to</summary>
    int Seen => _game.Exchange.AllSubscribers.OfType<AutomapMinimap>().Where(x => x.IsSubscribed).SelectMany(ConversationPlayer.Descendants).OfType<Sprite>().Count(x => x.IsSubscribed);

    /// <summary>It stayed on the screen behind the large map and in fights, as the dungeon itself is still there</summary>
    [GameDataFact]
    public void ItIsOnlySeenInTheDungeon()
    {
        Set(true);
        _game.Do("new_game Map.Jirinaar 45 44");
        _game.Run(0.2f);
        for (byte i = 0; i < 96; i++) // Nobody comes to talk
            Raise(new Formats.ScriptEvents.NpcOffEvent(i));
        Assert.Equal(1, Seen);

        foreach (var (name, begin, end) in new (string, Action, Action)[]
        {
            ("map", () => Raise(new ShowAutomapEvent()), () => Raise(new ShowAutomapEvent())),
            ("fight", () => Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)), () => Raise(new EndCombatEvent(CombatResult.Victory))),
            ("inventory", () => Raise(new InventoryOpenEvent(Base.PartyMember.Tom)), () => Raise(new InventoryCloseEvent())),
            ("menu", () => Raise(new PushSceneEvent(SceneId.MainMenu)), () => Raise(new PopSceneEvent()))
        })
        {
            begin();
            _game.Run(0.5f);
            Assert.NotEqual(SceneId.World3D, _game.Scene);
            Assert.True(Seen == 0, name);
            end();
            _game.Run(0.5f);
            Assert.Equal(SceneId.World3D, _game.Scene);
            Assert.True(Seen == 1, name);
        }
    }

    /// <summary>The extras can be opened over the dungeon, and nobody takes a step meanwhile</summary>
    [GameDataFact]
    public void TheSwitchWorksAtOnce()
    {
        Set(false);
        _game.Do("new_game Map.Jirinaar 45 44");
        _game.Run(0.2f);
        Raise(new StopClockEvent());
        foreach (var isOn in new[] { true, false, true })
        {
            Set(isOn);
            _game.Run(0.05f);
            Assert.Equal(isOn ? 1 : 0, Seen);
        }
    }
}
