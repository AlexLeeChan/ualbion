using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Gui.Menus;

/// <summary>
/// The modern, native-resolution main menu, rendered over the live 3D vista. All visuals/interaction
/// come from NativeMenuDialog; this just defines the items and wires the actions. The classic menu
/// stays available via Game.UI.ClassicMainMenu.
/// </summary>
public class ModernMainMenu : NativeMenuDialog
{
    protected override string Title => "ALBION";

    protected override void BuildWidgets()
    {
        bool loaded = TryResolve<IGameState>()?.Loaded == true;
        var logic = Resolve<IMainMenuLogic>();

        if (loaded) AddButton(Text(Base.SystemText.MainMenu_ContinueGame), () => Raise(new PopSceneEvent()), primary: true);
        else if (logic.IsProgramStart) AddButton(Text(Base.SystemText.MainMenu_ContinueGame), () => _ = Run(logic.ContinueLastGame), primary: true);
        AddButton(Text(Base.SystemText.MainMenu_NewGame), () => _ = Run(logic.NewGame), primary: !loaded && !logic.IsProgramStart);
        AddButton(Text(Base.SystemText.MainMenu_LoadGame), logic.HasSavedGames ? LoadGame : () => _ = Run(logic.TellNoSavedGames));
        if (TryResolve<IGameState>()?.CanSave == true) AddButton(Text(Base.SystemText.MainMenu_SaveGame), SaveGame);
        AddButton(Text(Base.SystemText.MainMenu_Options), OpenOptions);
        AddButton(Text(Base.UAlbionString.Extras), OpenExtras);
        if (logic.CanWatchFilms)
        {
            AddButton(Text(Base.SystemText.MainMenu_ViewIntro), () => _ = Run(() => logic.Watch(Base.Video.Intro)));
            AddButton(Text(Base.SystemText.MainMenu_Credits), () => _ = Run(() => logic.Watch(Base.Video.Credits)));
        }
        AddButton(Text(Base.SystemText.MainMenu_QuitGame), () => _ = Run(logic.Quit));
    }

    protected override void OnCancel()
    {
        if (TryResolve<IGameState>()?.Loaded == true)
            Raise(new PopSceneEvent());
    }

    async AlbionTask Run(System.Func<AlbionTask<bool>> action)
    {
        var exchange = Exchange;
        Detach();
        if (await action())
            Attach(exchange);
    }

    void LoadGame()
    {
        var menu = new ModernSaveMenu(false);
        var exchange = Exchange;
        menu.Closed += (_, id) => { Attach(exchange); if (id.HasValue) Raise(new LoadGameEvent(id.Value)); };
        Exchange.Attach(menu);
        Detach();
    }

    void SaveGame()
    {
        var menu = new ModernSaveMenu(true);
        var exchange = Exchange;
        menu.Closed += (_, id) => { Attach(exchange); if (id.HasValue) _ = Run(() => Resolve<IMainMenuLogic>().Save(id.Value)); };
        Exchange.Attach(menu);
        Detach();
    }

    void OpenOptions() => OpenSub(new ModernOptionsMenu());
    void OpenExtras() => OpenSub(new ModernExtrasMenu());

    void OpenSub(NativeMenuDialog menu)
    {
        var exchange = Exchange;
        menu.Closed += (_, _) => Attach(exchange);
        Exchange.Attach(menu);
        Detach();
    }
}
