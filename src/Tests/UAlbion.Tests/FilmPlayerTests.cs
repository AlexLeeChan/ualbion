using System;
using System.IO;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Smacker;
using UAlbion.Formats.Config;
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

    /// <summary>Whoever gives the keys and the mouse to a film has to give them back</summary>
    sealed class ModeListener : Component
    {
        public int Keys { get; private set; }
        public int Mouse { get; private set; }
        public ModeListener()
        {
            On<PushInputModeEvent>(_ => Keys++);
            On<PopInputModeEvent>(_ => Keys--);
            On<PushMouseModeEvent>(_ => Mouse++);
            On<PopMouseModeEvent>(_ => Mouse--);
        }
    }

    /// <summary>A film of 20 pictures with 8 x 8 points, 0.1 s each, and nothing on them. The parts of the game that aren't needed for it stay empty</summary>
    static SmackerFile BuildFilm(Action<byte[]> damage = null)
    {
        const int count = 20, header = 104, trees = 400;
        var data = new byte[header + 5 * count + trees];
        "SMK2"u8.CopyTo(data);
        foreach (var (place, value) in new[] { (4, 8), (8, 8), (12, count), (16, 100), (52, trees) })
            BitConverter.GetBytes(value).CopyTo(data, place);
        damage?.Invoke(data);
        return new SmackerFile(data);
    }

    /// <summary>The intro runs at every start of the program. Whatever is wrong with it, it only ends</summary>
    [GameDataTheory]
    [InlineData("nothing", 2.0f)]
    [InlineData("a picture in the middle", 1.2f)]
    [InlineData("the trees", 0)]
    [InlineData("the sound", 0)]
    public void DamagedFilmEndsTest(string damage, float seconds)
    {
        const int firstType = 104 + 4 * 20;
        var (game, sound) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        var modes = new ModeListener();
        game.Exchange.Attach(modes);
        bool isOver = false;
        var film = new Film(Base.Video.Intro, () => isOver = true, BuildFilm(data =>
        {
            switch (damage)
            {
                case "a picture in the middle": data[firstType + 12] = 1; break; // Says it has colours, but there are none
                case "the trees": data.AsSpan(data.Length - 400).Fill(0xff); break; // They never end
                case "the sound": BitConverter.GetBytes(0xc0000000 | 22050).CopyTo(data, 72); data[firstType + 3] = 2; break;
            }
        }));
        game.Exchange.Attach(film);
        if (damage == "nothing")
            Assert.Equal((1, 1), (modes.Keys, modes.Mouse));

        float time = 0;
        for (; !isOver && time < 5; time += 1 / 30.0f)
            game.Run(1 / 31.0f);

        Assert.True(isOver);
        Assert.Equal(seconds, time, 0.15f);
        Assert.Equal((0, 0), (modes.Keys, modes.Mouse));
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
