using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Scenes;
using Xunit;

namespace UAlbion.Tests;

/// <summary>What the main menu asks before it does something</summary>
[Collection(GameDataCollection.Name)]
public class MainMenuTests
{
    const ushort Slot = 97;

    sealed class Watcher : Component
    {
        public List<string> Films { get; } = [];
        public List<ushort> Saves { get; } = [];
        public List<ushort> Loads { get; } = [];
        public List<TextId> Messages { get; } = [];
        public int NewGames { get; private set; }
        public bool HasQuit { get; private set; }
        public Watcher()
        {
            On<PlayFilmEvent>(e => Films.Add(e.VideoId.ToString()));
            On<SaveGameEvent>(e => Saves.Add(e.Id));
            On<LoadGameEvent>(e => Loads.Add(e.Id));
            On<NewGameEvent>(_ => NewGames++);
            On<QuitEvent>(_ => HasQuit = true);
            On<ShowMessageEvent>(e => Messages.Add(e.TextId));
        }
    }

    static (HeadlessGame Game, MainMenuLogic Logic, Watcher Watcher) Start(bool isPlaying)
    {
        var game = new HeadlessGame(true);
        var logic = new MainMenuLogic();
        var watcher = new Watcher();
        game.Exchange.Attach(logic).Attach(watcher);
        if (isPlaying)
        {
            game.Exchange.Raise(new NewGameEvent(Base.Map.TorontoBegin, 33, 77), null);
            game.Run(0.2f);
        }
        else game.Exchange.Raise(new SetSceneEvent(SceneId.MainMenu), null);

        return (game, logic, watcher);
    }

    static bool Finish(HeadlessGame game, AlbionTask<bool> task, params IEvent[] answers)
    {
        foreach (var answer in answers)
        {
            Assert.False(task.IsCompleted, $"Nobody waits for {answer}");
            game.Exchange.Raise(answer, null);
            game.Run(0.1f);
        }

        for (int i = 0; i < 100 && !task.IsCompleted; i++)
        {
            game.Exchange.Raise(new SkipFilmEvent(), null);
            game.Run(0.1f);
        }

        Assert.True(task.IsCompleted, "The menu never comes back");
        return task.GetResult();
    }

    static readonly RespondEvent Yes = new(1);
    static readonly RespondEvent No = new(2);

    [GameDataFact]
    public void QuitTest()
    {
        var (game, logic, watcher) = Start(true);
        Assert.True(Finish(game, logic.Quit(), No)); // Back to the menu
        Assert.False(watcher.HasQuit);
        Assert.Empty(watcher.Saves);

        Assert.False(Finish(game, logic.Quit(), Yes));
        Assert.True(watcher.HasQuit);
        Assert.Equal([UAlbion.Game.State.Autosaver.AutosaveSlot], watcher.Saves); // The game isn't lost
        File.Delete(GetPath(game, UAlbion.Game.State.Autosaver.AutosaveSlot));
    }

    [GameDataFact]
    public void NewGameTest()
    {
        var (game, logic, watcher) = Start(false);
        Assert.True(logic.IsProgramStart);
        Assert.True(Finish(game, logic.NewGame(), No));
        Assert.Equal(0, watcher.NewGames);

        Assert.False(Finish(game, logic.NewGame(), Yes));
        Assert.Equal(["Video.Intro"], watcher.Films);
        Assert.Equal(1, watcher.NewGames);
        Assert.False(logic.IsProgramStart);

        Assert.False(Finish(game, logic.NewGame(), Yes));
        Assert.Single(watcher.Films); // Nobody has to watch it twice
        Assert.Equal(2, watcher.NewGames);
    }

    static string GetPath(HeadlessGame game, int slot) => game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{slot:D3}");
    static string GetName(string path)
    {
        using var s = AlbionSerdes.CreateReader(File.OpenRead(path));
        return SavedGame.GetName(s);
    }

    [GameDataFact]
    public void SaveAndContinueTest()
    {
        var (game, logic, watcher) = Start(true);
        var path = GetPath(game, Slot);
        if (File.Exists(path)) // Belongs to somebody
            return;

        static IEvent[] Type(string text) => text.EnumerateRunes().Select(IEvent (x) => new TextEntryCharEvent(x)).Append(new TextEntryCompleteEvent()).ToArray();
        try
        {
            Assert.True(Finish(game, logic.Save(Slot), new TextEntryCompleteEvent())); // Without a name nothing is saved
            Assert.False(File.Exists(path));

            Finish(game, logic.Save(Slot), Type("abc"));
            Assert.Equal("abc", GetName(path));

            Assert.True(Finish(game, logic.Save(Slot), No)); // Don't overwrite it
            Assert.Single(watcher.Saves);

            Finish(game, logic.Save(Slot), [Yes, .. Type("d")]); // The old name is still there
            Assert.Equal("abcd", GetName(path));

            var (next, nextLogic, nextWatcher) = Start(false);
            Assert.True(nextLogic.HasSavedGames);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            Assert.False(Finish(next, nextLogic.ContinueLastGame()));
            Assert.Equal([Slot], nextWatcher.Loads); // The newest one
            Assert.Empty(nextWatcher.Films);
            next.Run(0.5f);
            Assert.True(next.State.Loaded);
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// After the death of the party Escape led from the menu back to the map of the game that was over. The clock stood still, but one could
    /// open doors and pull handles there
    /// </summary>
    [GameDataTheory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)] // At the start of the program there is no game either
    public void EscapeOnlyGoesBackToAGameTest(bool isPlaying, bool isOver, bool goesBack)
    {
        var (game, _, _) = Start(isPlaying);
        if (isOver)
            game.Exchange.Raise(new GameOverEvent(), null);
        int back = 0;
        game.Exchange.Attach(new AdHocComponent("back", x => x.On<PopSceneEvent>(_ => back++))).Attach(new MainMenu());
        game.Exchange.Raise(new CloseWindowEvent(), null);
        Assert.Equal(goesBack ? 1 : 0, back);
    }

    /// <summary>At the end of the story the credits run, then there is only the main menu and nothing to continue</summary>
    [GameDataFact]
    public void EndOfTheStoryTest()
    {
        if (!System.IO.File.Exists(System.IO.Path.Combine(GameDataFactAttribute.BasePath, "ALBION", "CD", "VIDEO", "CREDITS.SMK"))) return; // Not every copy of the game has the films

        var (game, _, watcher) = Start(true);
        var task = game.Exchange.RaiseA(new TeleportEvent(MapId.None, 0, 0, Direction.Unchanged, 255, (byte)MapExitType.EndSequence), null);
        game.Run(0.5f);
        Assert.Equal(["Video.Credits"], watcher.Films);
        Assert.False(task.IsCompleted);
        Assert.True(game.State.Loaded);

        game.Exchange.Raise(new SkipFilmEvent(), null);
        game.Run(0.2f);
        Assert.Equal(SceneId.MainMenu, game.Scene);
        Assert.False(game.State.Loaded);
    }
}
