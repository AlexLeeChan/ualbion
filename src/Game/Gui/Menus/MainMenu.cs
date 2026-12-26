using System;
using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State;

namespace UAlbion.Game.Gui.Menus;

public class MainMenu : Dialog
{
    public MainMenu() : base(DialogPositioning.Center)
    {
        On<CloseWindowEvent>(_ =>
        {
            if (Resolve<IGameState>().Loaded) // Otherwise there is nothing to go back to, see the button
                Raise(new PopSceneEvent());
        });
    }

    protected override void Subscribed()
    {
        RemoveAllChildren();

        var state = Resolve<IGameState>();
        var elements = new List<IUiElement>
        {
            new Spacing(0, 2),
            new HorizontalStacker(
                new Spacing(5, 0),
                new BoldHeader(Base.SystemText.MainMenu_MainMenu),
                new Spacing(5, 0)),
            new Divider(CommonColor.Yellow3),
            new Spacing(0, 2),
        };

        var logic = Resolve<IMainMenuLogic>();
        void Entry(TextId text, Action action) => elements.Add(new Button(text).OnClick(action));
        void Task(TextId text, Func<AlbionTask<bool>> action) => Entry(text, () => _ = Run(action));

        if (state.Loaded)
            Entry(Base.SystemText.MainMenu_ContinueGame, () => Raise(new PopSceneEvent()));
        else if (logic.IsProgramStart)
            Task(Base.SystemText.MainMenu_ContinueGame, logic.ContinueLastGame);

        elements.Add(new Spacing(0, 4));
        Task(Base.SystemText.MainMenu_NewGame, logic.NewGame);
        if (logic.HasSavedGames) Entry(Base.SystemText.MainMenu_LoadGame, LoadGame);
        else Task(Base.SystemText.MainMenu_LoadGame, logic.TellNoSavedGames);
        if (state.CanSave)
            Entry(Base.SystemText.MainMenu_SaveGame, SaveGame);

        elements.Add(new Spacing(0, 4));
        Entry(Base.SystemText.MainMenu_Options, Options);
        elements.Add(new Button(Base.UAlbionString.Extras).OnClick(Extras)); // remake-only: opt-in enhancements
        if (logic.CanWatchFilms)
        {
            Task(Base.SystemText.MainMenu_ViewIntro, () => logic.Watch(Base.Video.Intro));
            Task(Base.SystemText.MainMenu_Credits, () => logic.Watch(Base.Video.Credits));
        }

        elements.Add(new Spacing(0, 4));
        Task(Base.SystemText.MainMenu_QuitGame, logic.Quit);
        elements.Add(new Spacing(0, 2));

        var stack = new VerticalStacker(elements);
        AttachChild(new DialogFrame(stack));
    }

    /// <summary>The menu disappears while something is asked or shown</summary>
    async AlbionTask Run(Func<AlbionTask<bool>> action)
    {
        var exchange = Exchange;
        Detach();
        if (await action())
            Attach(exchange);
    }

    void LoadGame()
    {
        var menu = new PickSaveSlotMenu(false, Base.SystemText.MainMenu_WhichSavedGameDoYouWantToLoad, 1);
        var exchange = Exchange;
        menu.Closed += (_, id) =>
        {
            Attach(exchange);
            if (id.HasValue)
                Raise(new LoadGameEvent(id.Value));
        };
        Exchange.Attach(menu);
        Detach();
    }

    void SaveGame()
    {
        var menu = new PickSaveSlotMenu(true, Base.SystemText.MainMenu_SaveOnWhichPosition, 1);
        var exchange = Exchange;
        menu.Closed += (_, id) =>
        {
            Attach(exchange);
            if (id.HasValue)
                _ = Run(() => Resolve<IMainMenuLogic>().Save(id.Value));
        };
        Exchange.Attach(menu);
        Detach();
    }

    void Options()
    {
        var optionsMenu = new OptionsMenu();
        var exchange = Exchange;
        optionsMenu.Closed += (_, _) => Attach(exchange);
        Exchange.Attach(optionsMenu);
        Detach();
    }

    void Extras()
    {
        var extrasMenu = new ExtrasMenu();
        var exchange = Exchange;
        extrasMenu.Closed += (_, _) => Attach(exchange);
        Exchange.Attach(extrasMenu);
        Detach();
    }
}