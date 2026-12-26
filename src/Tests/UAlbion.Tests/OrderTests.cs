using System;
using System.Collections;
using System.Linq;
using System.Numerics;
using System.Reflection;
using UAlbion.Api.Eventing;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Audio;
using UAlbion.Game.Combat;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Status;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// "The last one wins" and "nobody has told him": faults of these two kinds that were in the program. The tests of <see cref="OrderAudit"/> look for
/// more of them
/// </summary>
[Collection(GameDataCollection.Name)]
public class OrderTests
{
    static T Field<T>(object from, string name) => (T)from.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(from);
    static T Get<T>(MouseGame game) where T : class => game.Exchange.AllSubscribers.OfType<T>().Distinct().Single();
    static Vector3 Where(MouseGame game) => game.Game.Party.Leader.GetPosition();
    static string Read(MouseGame game, string field) => string.Concat(Field<IText>(Get<StatusBar>(game), field).GetBlocks().Select(x => x.Text));
    static int WayOf(MouseGame game) => Field<ICollection>(Get<SelectionHandler2D>(game), "_path").Count;

    static MouseGame Start(string map)
    {
        var game = new MouseGame(map);
        Get<StatusBar>(game).Remove(); // Every screen has its own, as in the real game
        foreach (var id in new[] { SceneId.World2D, SceneId.World3D, SceneId.Inventory, SceneId.Combat, SceneId.Automap })
            ((Container)game.Exchange.Resolve<ISceneManager>().GetScene(id)).Add(new StatusBar());
        return game;
    }

    /// <summary>Q, E, R and Z show what can be done with the squares around, as long as they are held. They lie beside W, A, S and D</summary>
    [GameDataTheory]
    [InlineData(Key.Q)]
    [InlineData(Key.E)]
    [InlineData(Key.R)]
    [InlineData(Key.Z)]
    public void AClickWalksAfterATouchOfTheKeys(Key key)
    {
        var game = Start("Map.TorontoBegin 31 76");
        game.Hold(key, 3);
        game.Frames(3);
        var before = Where(game);
        game.Point((205, 95));
        game.Click();
        game.Frames(60);
        Assert.NotEqual(before, Where(game));
    }

    [GameDataFact]
    public void MessagesBelongToTheirTime()
    {
        var game = Start("Map.TorontoBegin 31 76");
        void Say(string text) { game.Raise(new DescriptionTextEvent(new LiteralText(text))); game.Frames(3); Assert.Equal(text, Read(game, "_descriptionSource")); }
        void Backpack(bool isOpen) { game.Raise(isOpen ? new InventoryOpenEvent(Base.PartyMember.Tom) : new InventoryCloseEvent()); game.Frames(3); }

        Backpack(true);
        Say("In the backpack");
        Backpack(false);
        Assert.Equal("", Read(game, "_descriptionSource"));
        Backpack(true);
        Assert.Equal("", Read(game, "_descriptionSource"));
        Say("Another one"); // And it stays its ten seconds
        game.Frames(270);
        Assert.Equal("Another one", Read(game, "_descriptionSource"));
        game.Frames(60);
        Assert.Equal("", Read(game, "_descriptionSource"));
        Backpack(false);

        Say("Of the game before");
        game.Raise(new HoverTextEvent(new LiteralText("Too far away")));
        game.Game.Do("new_game Map.TorontoBegin 31 76");
        game.Frames(3);
        Assert.Equal(("", ""), (Read(game, "_descriptionSource"), Read(game, "_hoverSource")));
    }

    /// <summary>The right button is held in 3D until the hint comes, and then the backpack is opened. Afterwards the same hint comes again</summary>
    [GameDataFact]
    public void TheSameHintComesAgain()
    {
        var game = Start("Map.Jirinaar 45 54");
        var handler = Get<SelectionHandler3D>(game);
        var method = typeof(SelectionHandler3D).GetMethod("SetHint", BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Hint() => method.Invoke(handler, [Base.SystemText.MapPopup_TooFarAway]);
        Hint();
        var text = Read(game, "_hoverSource");
        Assert.NotEqual("", text);
        game.Raise(new InventoryOpenEvent(Base.PartyMember.Tom));
        game.Frames(3);
        game.Raise(new InventoryCloseEvent());
        game.Frames(3);
        Assert.Equal("", Read(game, "_hoverSource"));
        Hint();
        Assert.Equal(text, Read(game, "_hoverSource"));
    }

    /// <summary>A click has sent the party somewhere, and on the way something else begins</summary>
    [GameDataTheory]
    [InlineData("scene")]
    [InlineData("jump")]
    [InlineData("nothing")]
    public void AWayEndsWhereSomethingElseBegins(string what)
    {
        var game = Start("Map.Nakiridaani 120 120");
        foreach (var place in new[] { (330, 60), (30, 60), (180, 20), (330, 170), (30, 170), (300, 100), (60, 100) })
        {
            game.Point(place);
            game.Click();
            game.Frames(4);
            if (WayOf(game) > 3)
                break;
        }

        Assert.True(WayOf(game) > 3, "nowhere to go");
        if (what == "scene") game.Raise(new DoScriptEvent(new ScriptId(UAlbion.Config.AssetType.Script, 1)));
        if (what == "jump") game.Raise(new PartyJumpEvent(121, 121));
        Assert.Equal(what == "nothing", WayOf(game) > 0);
    }

    /// <summary>A script has switched the sounds off. The main menu and films only pause them</summary>
    [GameDataFact]
    public void SoundsStayOff()
    {
        var (game, output) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        bool AreOn() => game.Exchange.Resolve<ISoundSystem>() is SoundSystem { Mixer.EffectsOn: true };
        void Pause(bool isPaused) => game.Exchange.Raise(new PauseSoundEvent(isPaused), null);
        Assert.True(AreOn());
        Pause(true);
        Assert.True(!AreOn() && output.IsPaused);
        Pause(false);
        Assert.True(AreOn() && !output.IsPaused);

        game.Exchange.Raise(new SoundFxOffEvent(), null);
        Assert.False(AreOn());
        Pause(true);
        Pause(false);
        Assert.False(AreOn());

        Pause(true); // Switched off, or on by another map, while the menu is there
        game.Exchange.Raise(new MapInitEvent(), null);
        Assert.False(AreOn());
        Pause(false);
        Assert.True(AreOn());
    }

    /// <summary>The right button is held while another screen comes. The pointer is a common one afterwards, and the list of its modes is as long as before</summary>
    [GameDataTheory]
    [InlineData("Map.TorontoBegin 31 76", "backpack")]
    [InlineData("Map.TorontoBegin 31 76", "fight")]
    [InlineData("Map.TorontoBegin 31 76", "film")]
    [InlineData("Map.Jirinaar 45 54", "backpack")]
    [InlineData("Map.Jirinaar 45 54", "film")]
    public void TheRightButtonIsForgotten(string map, string other)
    {
        var game = Start(map);
        game.Point((180, 90));
        var (mode, modes) = (game.Input.MouseMode, game.Input.MouseModeStack.ToList());
        for (int i = 0; i < 3; i++)
        {
            game.Press(MouseButton.Right);
            game.Frames(3);
            Assert.Equal(MouseMode.RightButtonHeld, game.Input.MouseMode);
            bool isOver = false;
            switch (other)
            {
                case "backpack": game.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); break;
                case "fight": game.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)); break;
                case "film": game.Exchange.Attach(new Film(Base.Video.Intro, () => isOver = true, FilmPlayerTests.BuildFilm())); break;
            }

            game.Frames(3);
            game.Release(MouseButton.Right);
            game.Frames(3);
            switch (other)
            {
                case "backpack": game.Raise(new InventoryCloseEvent()); break;
                case "fight": game.Raise(new EndCombatEvent(CombatResult.Retreat)); break;
                case "film": while (!isOver) game.Frame(); break;
            }

            game.Frames(3);
            Assert.Equal((mode, false), (game.Input.MouseMode, game.IsMenuOpen));
            Assert.Equal(modes, game.Input.MouseModeStack);
            Assert.False(Field<bool>(map.Contains("Jirinaar", StringComparison.Ordinal) ? Get<SelectionHandler3D>(game) : Get<SelectionHandler2D>(game), "_isHeld"));
        }

        game.Click(MouseButton.Right); // And as always
        game.Frames(3);
        Assert.True(game.IsMenuOpen);
    }
}
