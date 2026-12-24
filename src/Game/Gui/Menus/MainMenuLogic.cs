using System;
using System.IO;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Save;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Gui.Menus;

/// <summary>
/// What the entries of the main menu do and what is asked before (MAINMENU.C), for both looks of the menu. The tasks tell whether the menu
/// is needed again afterwards.
/// </summary>
public interface IMainMenuLogic
{
    /// <summary>Nothing has been played yet, so that "Continue" stands for the game that was saved last</summary>
    bool IsProgramStart { get; }
    bool CanWatchFilms { get; }
    bool HasSavedGames { get; }
    AlbionTask<bool> NewGame();
    AlbionTask<bool> ContinueLastGame();
    AlbionTask<bool> Save(ushort slot);
    AlbionTask<bool> Quit();
    AlbionTask<bool> Watch(Base.Video film);
    AlbionTask<bool> TellNoSavedGames();
}

public class MainMenuLogic : GameServiceComponent<IMainMenuLogic>, IMainMenuLogic
{
    const ushort HighestSlot = 99;
    int _savedSteps = -1; // When the game that is running was saved
    bool _hasSeenIntro;

    public MainMenuLogic()
    {
        On<SaveGameEvent>(_ => _savedSteps = CurrentStep);
        OnAsync<ProgramStartEvent>(async e =>
        {
            Raise(new SetSceneEvent(Scenes.SceneId.MainMenu));
            if (e.ShowIntro && ReadVar(V.Game.Ui.IntroAtStart))
                await Watch(Base.Video.Intro);
        });
    }

    int CurrentStep => TryResolve<IGameState>()?.TickCount ?? 0;
    public bool IsProgramStart => TryResolve<IGameState>() is not { } state || state.Session == 0;
    public bool CanWatchFilms => TryResolve<UAlbion.Game.Combat.ICombatManager>()?.IsFighting != true;

    string GetPath(int slot) => Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{slot:D3}");
    bool Exists(int slot) => Resolve<IFileSystem>().FileExists(GetPath(slot));

    public bool HasSavedGames
    {
        get
        {
            for (int i = 1; i <= HighestSlot; i++)
                if (Exists(i))
                    return true;
            return false;
        }
    }

    public async AlbionTask<bool> Watch(Base.Video film)
    {
        await RaiseA(new PlayFilmEvent(film));
        _hasSeenIntro |= film == Base.Video.Intro;
        return true;
    }

    public async AlbionTask<bool> NewGame()
    {
        if (!await RaiseQueryA(new YesNoPromptEvent(Base.SystemText.MainMenu_DoYouReallyWantToStartANewGame)))
            return true;

        await Begin();
        return false;
    }

    async AlbionTask Begin()
    {
        // The original only shows the intro when the program starts. Whoever has just seen it there is spared the second time
        if (!_hasSeenIntro)
            await Watch(Base.Video.Intro);

        await RaiseA(new NewGameEvent(Base.Map.TorontoBegin, 31, 76)); // TODO: Move this to config?
    }

    public async AlbionTask<bool> ContinueLastGame()
    {
        int last = 0;
        var time = DateTime.MinValue;
        for (int i = 1; i <= HighestSlot; i++)
        {
            if (!Exists(i) || File.GetLastWriteTimeUtc(GetPath(i)) is var written && written <= time)
                continue;

            last = i;
            time = File.GetLastWriteTimeUtc(GetPath(i));
        }

        if (last == 0)
            await Begin();
        else
            Raise(new LoadGameEvent((ushort)last));

        return false;
    }

    public async AlbionTask<bool> TellNoSavedGames()
    {
        await RaiseA(new ShowMessageEvent(Base.SystemText.MainMenu_NoSavedGamesFound));
        return true;
    }

    public async AlbionTask<bool> Save(ushort slot)
    {
        string name = "";
        if (Exists(slot))
        {
            if (!await RaiseQueryA(new YesNoPromptEvent(Base.SystemText.MainMenu_DoYouReallyWantToOverwriteThisSavedGame)))
                return true;

            using var s = AlbionSerdes.CreateReader(Resolve<IFileSystem>().OpenRead(GetPath(slot)));
            name = SavedGame.GetName(s) ?? "";
        }

        name = await RaiseQueryA(new TextPromptEvent { Title = Base.SystemText.MainMenu_PleaseEnterANameForThisSavedGame, Value = name });
        if (!string.IsNullOrWhiteSpace(name)) // Otherwise nothing is saved
            Raise(new SaveGameEvent(slot, name));

        return true;
    }

    public async AlbionTask<bool> Quit()
    {
        if (!await RaiseQueryA(new YesNoPromptEvent(Base.SystemText.MainMenu_DoYouReallyWantToQuit)))
            return true;

        // The original keeps a game that hasn't been saved in a place of its own. Here that is the place of the automatic saves.
        if (TryResolve<IGameState>() is { CanSave: true } && _savedSteps != CurrentStep)
            Raise(new SaveGameEvent(Autosaver.AutosaveSlot, Assets.LoadStringSafe(Base.UAlbionString.Autosave)));

        Raise(new QuitEvent());
        return false;
    }
}

[Event("program_start", "Shows the intro and then the main menu")]
public class ProgramStartEvent(bool showIntro = true) : GameEvent
{
    [EventPart("intro", true, true)] public bool ShowIntro { get; } = showIntro;
}
