using System;
using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game;
using UAlbion.Game.Audio;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The game with a sound device that only writes down what it is asked for</summary>
static class SoundTestGame
{
    public sealed class FakeOutput : ServiceComponent<ISoundOutput>, ISoundOutput
    {
        sealed class Channel : ISoundChannel
        {
            public bool IsPlaying { get; private set; } = true;
            public void Change(SoundSettings settings) { }
            public void Stop() => IsPlaying = false;
        }

        public List<string> Log { get; } = [];
        public ISoundChannel FilmSound { get; private set; }
        public bool IsPaused { get; set; }
        public ISoundChannel PlaySample(SampleId id, SoundSettings settings, bool isLooping)
        {
            Log.Add($"sample {id.Id} {settings.Volume} {settings.Frequency}{(isLooping ? " loop" : "")}");
            return new Channel();
        }

        public ISoundChannel PlayFilm(ISample sound) => FilmSound = new Channel();
        public void PlaySong(SongId id) => Log.Add($"song {id.Id}");
        public void PlayAmbientSong(SongId id) => Log.Add($"ambient {id.Id}");
        public void PlayJingle(SongId id) => Log.Add($"jingle {id.Id}");
    }

    public static (HeadlessGame, FakeOutput) Start(string place = null, IComponent random = null)
    {
        var game = new HeadlessGame(true, random);
        var sound = new FakeOutput();
        game.Exchange.Attach(sound).Attach(new SoundSystem());
        if (place != null)
        {
            game.Do($"new_game {place}");
            game.Run(0.2f);
        }

        return (game, sound);
    }

    public static float Measure(HeadlessGame game, string e, float limit)
    {
        var task = game.Exchange.RaiseA(Event.Parse(e, out _), null);
        float time = 0;
        for (; !task.IsCompleted && time < limit; time += 1 / 30.0f)
            game.Run(1 / 31.0f); // One picture
        Assert.True(task.IsCompleted, $"{e} isn't over after {limit} s");
        return time;
    }
}
