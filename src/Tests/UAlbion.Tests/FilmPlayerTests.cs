using System;
using System.IO;
using System.Linq;
using System.Numerics;
using UAlbion.Game;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Intro and credits while they are shown</summary>
[Collection(GameDataCollection.Name)]
public class FilmPlayerTests
{
    static bool HasFilms => File.Exists(Path.Combine(GameDataFactAttribute.BasePath, "ALBION", "CD", "VIDEO", "INTRO.SMK"));

    [GameDataFact]
    public void FilmRunsWithItsSoundAndCanBeSkippedTest()
    {
        if (!HasFilms) return;
        var (game, sound) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        var task = game.Exchange.RaiseA(new PlayFilmEvent(Base.Video.Intro), null);
        game.Run(3);
        var film = game.Exchange.Resolve<IVideoManager>() is VideoManager manager ? ConversationPlayer.Descendants(manager).OfType<Film>().Single() : null;
        Assert.InRange(film!.Frame, 28, 30);
        Assert.True(sound.IsPaused);
        Assert.True(sound.FilmSound.IsPlaying);

        game.Exchange.Raise(new SkipFilmEvent(true), null); // The mouse doesn't end it
        Assert.False(task.IsCompleted);
        game.Exchange.Raise(new SkipFilmEvent(), null);
        Assert.True(task.IsCompleted);
        Assert.False(sound.FilmSound.IsPlaying);
        Assert.False(sound.IsPaused);

        Assert.Equal(96.6f, SoundTestGame.Measure(game, "play_film Video.Credits", 120), 0.3f); // Runs to its end
        Assert.False(sound.IsPaused);
    }

    /// <summary>The original shows films in 320 x 200 on the whole screen, on which the game has 360 x 240</summary>
    [Theory]
    [InlineData(1440, 960, 320, 180, 0, 48, 1440, 864)]
    [InlineData(1440, 960, 320, 200, 0, 0, 1440, 960)]
    [InlineData(1920, 1080, 320, 200, 150, 0, 1620, 1080)] // Wide windows keep something free at the sides
    [InlineData(1920, 1080, 320, 180, 150, 54, 1620, 972)]
    [InlineData(1000, 960, 320, 200, 0, 146.7f, 1000, 666.7f)]
    public void PlaceOfFilmsTest(float width, float height, float filmWidth, float filmHeight, float x, float y, float w, float h)
    {
        var (position, size) = Film.GetPlace(new Vector2(width, height), new Vector2(filmWidth, filmHeight));
        Assert.Equal((x, y, w, h), (MathF.Round(position.X, 1), MathF.Round(position.Y, 1), MathF.Round(size.X, 1), MathF.Round(size.Y, 1)));
    }
}
