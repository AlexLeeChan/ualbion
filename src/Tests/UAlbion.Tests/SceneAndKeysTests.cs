using UAlbion.Core;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Whoever holds an arrow key when a scene or a text begins. Works with the real maps.</summary>
[Collection(GameDataCollection.Name)]
public class SceneAndKeysTests
{
    static (int X, int Y) At(HeadlessGame game)
    {
        var position = game.Party.Leader.GetPosition();
        return ((int)position.X, (int)position.Y);
    }

    static void Frame(HeadlessGame game, (int X, int Y)? key)
    {
        if (key is var (x, y))
            game.Exchange.Raise(new PartyMoveEvent(x, y), null); // This is what the binding of a key does in every picture

        game.Run(1 / 60f);
    }

    static HeadlessGame LeaveTheCabin()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 39 74");
        for (int i = 0; i < 300 && game.Exchange.Resolve<IEventManager>().Contexts.Count == 0; i++)
            Frame(game, (0, -1));
        Assert.NotEmpty(game.Exchange.Resolve<IEventManager>().Contexts); // Christine
        return game;
    }

    /// <summary>Tom takes two steps up and four to the right, and stands beside Christine. With the key he went through the wall</summary>
    [GameDataTheory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(5000)]
    public void AHeldKeyDoesNotDisturbAScene(int frames)
    {
        var game = LeaveTheCabin();
        var events = game.Exchange.Resolve<IEventManager>();
        for (int i = 0; events.Contexts.Count > 0; i++)
        {
            Assert.True(i < 5000, "the scene never ends");
            Frame(game, i < frames ? (0, -1) : null);
            if (i % 10 == 9)
                game.Exchange.Raise(new DismissMessageEvent(), null);
        }

        Assert.Equal((43, 66), At(game));
        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>The same in the first person: nobody walks or turns away while he is reading</summary>
    [GameDataFact]
    public void NobodyWalksBehindATextInTowns()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.Jirinaar 56 18");
        game.Run(0.5f);
        (float X, float Y, float Yaw) Now() => (game.Party.Leader.GetPosition().X, game.Party.Leader.GetPosition().Z, game.Exchange.Resolve<UAlbion.Game.State.ISceneManager>().ActiveScene.Camera.Yaw);
        void Steer()
        {
            for (int i = 0; i < 20; i++)
            {
                game.Exchange.Raise(new PartyMove3DEvent(0, 1, 1), null); // Backwards and round, that is free here
                game.Run(1 / 60f);
            }
        }

        game.Exchange.RaiseA(new YesNoPromptEvent((UAlbion.Formats.Ids.TextId)Base.SystemText.MapPopup_ReallyRest), null);
        game.Exchange.Raise(new StopClockEvent(), null);
        var before = Now();
        Steer();
        game.Exchange.Raise(new PartyTurn3DEvent(90), null);
        game.Run(1);
        Assert.Equal(before, Now());

        game.Exchange.Raise(new RespondEvent(2), null);
        game.Exchange.Raise(new StartClockEvent(), null);
        Steer();
        var after = Now();
        Assert.NotEqual((before.X, before.Y), (after.X, after.Y));
        Assert.NotEqual(before.Yaw, after.Yaw);
    }

    /// <summary>A key that was pressed behind a text is forgotten when the text is closed</summary>
    [GameDataFact]
    public void NobodyWalksBehindAText()
    {
        var game = new HeadlessGame(true);
        game.Exchange.RaiseA(new NewGameEvent(Base.Map.TorontoBegin, 31, 76), null); // Tom's dream
        game.Run(0.5f);
        Assert.False(game.Exchange.Resolve<IClock>().IsRunning);
        var before = At(game);
        for (int i = 0; i < 30; i++)
            Frame(game, (1, 0));

        for (int i = 0; i < 5; i++)
        {
            game.Exchange.Raise(new DismissMessageEvent(), null);
            game.Run(0.5f);
        }

        Assert.True(game.Exchange.Resolve<IClock>().IsRunning);
        Assert.Equal(before, At(game));
    }
}
