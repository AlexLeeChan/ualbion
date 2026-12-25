using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// The windows of the menus belong to the whole program and not to a screen. They stayed over whatever came next: with the options open Ctrl+F9 loads a game, and OK
/// put the main menu into the world. The extras can be opened in the world too (F8), and there the clock ran on
/// </summary>
[Collection(GameDataCollection.Name)]
public class MenuWindowsTests
{
    readonly HeadlessGame _game = new(true);
    void Raise(IEvent e) => _game.Exchange.Raise(e, null);
    bool IsClockRunning => _game.Exchange.Resolve<IClock>().IsRunning;

    static readonly Dictionary<string, Func<Component>> Windows = new()
    {
        ["options"] = () => new OptionsMenu(),
        ["extras"] = () => new ExtrasMenu(),
        ["list"] = () => new PickSaveSlotMenu(false, Base.SystemText.MainMenu_WhichSavedGameDoYouWantToLoad, 1),
        ["modern options"] = () => new ModernOptionsMenu(),
        ["modern extras"] = () => new ModernExtrasMenu(),
        ["modern list"] = () => new ModernSaveMenu(false)
    };

    public static TheoryData<string> Ways => ["another game", "a map in 2D", "inventory", "map", "fight", "main menu"];

    void Go(string way)
    {
        switch (way)
        {
            case "another game": _game.Do("new_game Map.Jirinaar 45 40"); break; // The same kind of screen
            case "a map in 2D": _game.Do("new_game Map.Nakiridaani 120 120"); break; // Another kind
            case "inventory": Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); break;
            case "map": Raise(new ShowAutomapEvent()); break;
            case "fight": Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)); break;
            case "main menu": Raise(new PushSceneEvent(SceneId.MainMenu)); break;
            default: throw new ArgumentOutOfRangeException(nameof(way), way, null);
        }
    }

    void ComeBack(string way)
    {
        switch (way)
        {
            case "inventory": Raise(new InventoryCloseEvent()); break;
            case "map": Raise(new ShowAutomapEvent()); break;
            case "fight": Raise(new EndCombatEvent(CombatResult.Victory)); break;
            case "main menu": Raise(new PopSceneEvent()); break;
        }

        _game.Run(1);
    }

    void Begin()
    {
        _game.Do("new_game Map.Jirinaar 45 44");
        _game.Run(0.2f);
        for (byte i = 0; i < 96; i++) // Nobody comes to talk
            Raise(new NpcOffEvent(i));
        Assert.Equal(SceneId.World3D, _game.Scene);
        Assert.True(IsClockRunning);
    }

    [GameDataTheory]
    [MemberData(nameof(Ways))]
    public void TheyDisappearWithTheScreen(string way)
    {
        foreach (var (name, build) in Windows)
        {
            Begin();
            var window = build();
            _game.Exchange.Attach(window);
            Assert.True(window.IsSubscribed);
            Go(way);
            Assert.False(window.IsSubscribed, $"{name}: still there");
            Assert.Null(window.Parent);
        }

        Assert.Empty(_game.Observer.Errors);
    }

    /// <summary>What was only tried out in the extras is as before, like after a right click</summary>
    [GameDataFact]
    public void NothingIsKeptThatWasNotConfirmed()
    {
        Begin();
        var settings = _game.Exchange.Resolve<ISettings>();
        var window = new ExtrasMenu();
        _game.Exchange.Attach(window);
        window.GetSize();
        Press(window, "Highlight interactable");
        Assert.True(V.Game.Graphics.HighlightInteractableTiles.Read(settings));
        Go("another game");
        Assert.False(V.Game.Graphics.HighlightInteractableTiles.Read(settings));
    }

    List<IDialog> Shown()
    {
        var e = new CollectDialogsEvent();
        Raise(e);
        return e.Dialogs;
    }

    static void Press(IComponent window, string text)
    {
        var button = ConversationPlayer.Descendants(window).OfType<Button>()
            .Single(b => ConversationPlayer.Descendants(b).OfType<UiTextBlock>().Any(x => x.Block.Text.StartsWith(text, StringComparison.Ordinal)));
        button.Receive(new HoverEvent(), null);
        button.Receive(new UiLeftClickEvent(), null);
        button.Receive(new UiLeftReleaseEvent(), null);
    }

    /// <summary>The main menu goes away while one of its windows is open. It must not come back in the world, but in its own screen it has to</summary>
    [GameDataFact]
    public void TheMainMenuStaysInItsScreen()
    {
        _game.Exchange.Attach(new MainMenuLogic());
        var menu = new MainMenu();
        ((Container)_game.Exchange.Resolve<ISceneManager>().GetScene(SceneId.MainMenu)).Add(menu);
        OptionsMenu Open()
        {
            Go("main menu");
            Assert.Contains(menu, Shown());
            menu.GetSize();
            Press(menu, "Options");
            Assert.DoesNotContain(menu, Shown());
            return Assert.Single(Shown().OfType<OptionsMenu>());
        }

        Begin();
        Open();
        Go("another game");
        _game.Run(0.2f);
        Assert.Empty(Shown().Where(x => x is MainMenu or OptionsMenu));
        Assert.True(IsClockRunning);

        // The film is in the same screen, and the menu is needed after it
        var options = Open();
        Raise(new PlayFilmEvent(Base.Video.Intro));
        Assert.False(options.IsSubscribed);
        Assert.Contains(menu, Shown());
        Raise(new SkipFilmEvent());
        _game.Run(0.2f);
        Assert.Contains(menu, Shown());
        ComeBack("main menu");
        Assert.DoesNotContain(menu, Shown());
        Assert.True(IsClockRunning);
    }

    ModernExtrasMenu Extras => Shown().OfType<ModernExtrasMenu>().SingleOrDefault();

    /// <summary>F8 in the world: time stands still, and goes on however the window disappears</summary>
    [GameDataFact]
    public void TheWorldStandsStillBehindTheExtras()
    {
        _game.Exchange.Attach(new ExtrasMenuManager());
        Begin();
        var state = _game.State;
        foreach (var close in (Action[])[() => Raise(new ShowExtrasMenuEvent()), () => Raise(new CloseWindowEvent()), () => Extras.Receive(new UiRightClickEvent(), null), () => Raise(new PlayFilmEvent(Base.Video.Intro))])
        {
            Raise(new ShowExtrasMenuEvent());
            Assert.NotNull(Extras);
            var (time, ticks) = (state.Time, state.TickCount);
            _game.Run(2);
            Assert.Equal((time, ticks), (state.Time, state.TickCount));
            close();
            Assert.Null(Extras);
            Raise(new SkipFilmEvent());
            _game.Run(1);
            Assert.True(state.Time > time && state.TickCount > ticks);
        }

        Raise(new StopClockEvent()); // Whoever has stopped it before, e.g. a talk, wants it to stay like that
        Raise(new ShowExtrasMenuEvent());
        Raise(new ShowExtrasMenuEvent());
        Assert.False(IsClockRunning);
    }

    [GameDataTheory]
    [MemberData(nameof(Ways))]
    public void TheClockIsRightAfterAnotherScreen(string way)
    {
        _game.Exchange.Attach(new ExtrasMenuManager());
        Begin();
        Raise(new ShowExtrasMenuEvent());
        Go(way);
        Assert.Null(Extras);
        bool isWorld = way is "another game" or "a map in 2D";
        _game.Run(0.2f);
        Assert.Equal(isWorld, IsClockRunning);
        ComeBack(way);
        Assert.True(IsClockRunning);
        Raise(new ShowExtrasMenuEvent()); // Opens, and doesn't close what isn't there
        Assert.NotNull(Extras);
        Assert.False(IsClockRunning);
    }
}
