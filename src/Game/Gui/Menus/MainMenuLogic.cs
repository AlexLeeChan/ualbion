using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using UAlbion.Game.Text;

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
    int _savedSteps = -1; // When the game that is running was saved
    int _toldAt = -1; // It couldn't be saved at this moment of the game, and he knows it
    bool _hasSeenIntro;

    public MainMenuLogic()
    {
        On<GameSavedEvent>(_ => _savedSteps = CurrentStep);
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

    string GetPath(int slot) => SavedGameList.GetPath(Resolve<IPathResolver>(), slot);
    bool Exists(int slot) => Resolve<IFileSystem>().FileExists(GetPath(slot));

    public bool HasSavedGames
    {
        get
        {
            for (int i = 1; i <= SavedGameList.HighestPlace; i++)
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
        SavedGameInfo.MendAll(Resolve<IFileSystem>(), Assets, Resolve<IPathResolver>(), x => Warn(x));
        var games = SavedGameList.Read(Resolve<IFileSystem>(), Resolve<IPathResolver>(), false);
        if (games.Count == 0)
        {
            await Begin();
            return false;
        }

        // The one on top of the list. If it can't be read, the player is told so, and it is the turn of the next one. One sentence, however many there are
        var damaged = new List<ushort>();
        foreach (var (place, _) in games)
        {
            if (!SavedGameInfo.IsReadable(Resolve<IFileSystem>(), Assets, GetPath(place)))
            {
                damaged.Add(place);
                continue;
            }

            await TellDamaged(damaged);
            damaged.Clear();
            var loading = RaiseA(new LoadGameEvent(place));
            if (!IsProgramStart)
                return false;

            await loading; // Until he has read it
        }

        await TellDamaged(damaged);
        return true;
    }

    async AlbionTask TellDamaged(List<ushort> places)
    {
        const int most = 6;
        if (places.Count == 0)
            return;

        var numbers = string.Join(", ", places.Take(most)) + (places.Count > most ? "..." : "");
        await RaiseA(new ShowMessageEvent(Resolve<ITextFormatter>().Format((TextId)(places.Count == 1 ? Base.UAlbionString.DamagedSavedGame : Base.UAlbionString.DamagedSavedGames), numbers)));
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

            name = SavedGameInfo.Load(Resolve<IFileSystem>(), GetPath(slot))?.Name ?? ""; // None if it is damaged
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
        {
            await RaiseA(new SaveGameEvent(Autosaver.AutosaveSlot, Assets.LoadStringSafe(Base.UAlbionString.Autosave)));
            if (_savedSteps != CurrentStep && _toldAt != CurrentStep) // He has just been told. Perhaps another place works. If nothing has been played since then, he ends it all the same
            {
                _toldAt = CurrentStep;
                return true;
            }
        }

        Raise(new QuitEvent());
        return false;
    }
}

[Event("program_start", "Shows the intro and then the main menu")]
public class ProgramStartEvent(bool showIntro = true) : GameEvent
{
    [EventPart("intro", true, true)] public bool ShowIntro { get; } = showIntro;
}
