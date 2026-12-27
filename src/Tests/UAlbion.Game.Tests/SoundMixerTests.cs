using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Audio;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>The rules for sounds, without a sound device</summary>
public class SoundMixerTests
{
    sealed class FakeChannel(SampleId id, SoundSettings settings, bool isLooping) : ISoundChannel
    {
        public SampleId Id => id;
        public bool IsLooping => isLooping;
        public SoundSettings Settings { get; private set; } = settings;
        public bool IsPlaying { get; set; } = true;
        public void Change(SoundSettings x) => Settings = x;
        public void Stop() => IsPlaying = false;
    }

    sealed class FakeOutput : ISoundOutput
    {
        public List<FakeChannel> Started { get; } = [];
        public IEnumerable<FakeChannel> Playing => Started.Where(x => x.IsPlaying);
        public bool IsPaused { get; set; }
        public ISoundChannel PlaySample(SampleId id, SoundSettings settings, bool isLooping)
        {
            Started.Add(new FakeChannel(id, settings, isLooping));
            return Started[^1];
        }

        public ISoundChannel PlayFilm(ISample sound) => null;
        public void PlaySong(SongId id) { }
        public void PlayAmbientSong(SongId id) { }
        public void PlayJingle(SongId id) { }
    }

    sealed class FakeRandom(params int[] numbers) : IRandom
    {
        int _i;
        public int Generate(int max) => numbers.Length == 0 ? 0 : numbers[_i++ % numbers.Length] % max;
    }

    static SampleId Sample(int number) => new(AssetType.Sample, number);

    static (SoundMixer Mixer, FakeOutput Output) Build(params int[] random)
    {
        var output = new FakeOutput();
        return (new SoundMixer(output, new FakeRandom(random)) { Range = 20 }, output);
    }

    [Fact]
    public void DefaultValuesTest()
    {
        var (mixer, output) = Build();
        mixer.Play(Sample(1), 80, 0, 0, 0);
        mixer.Play(Sample(2), 80, 60, 0, 15000);
        Assert.Empty(output.Started); // Only the next update starts them
        mixer.Update();
        Assert.Equal(new SoundSettings(100, 11000, 64), output.Started[0].Settings);
        Assert.Equal(new SoundSettings(60, 15000, 64), output.Started[1].Settings);
        Assert.False(output.Started[0].IsLooping);
    }

    [Theory]
    [InlineData(0, 75, 10975)] // Variability 50: 25 less to 25 more
    [InlineData(4999, 124, 11024)]
    [InlineData(2500, 100, 11000)]
    public void VariabilityTest(int random, int volume, int frequency)
    {
        var (mixer, output) = Build(random);
        mixer.Play(Sample(1), 80, 100, 50, 0);
        mixer.Update();
        Assert.Equal(new SoundSettings(volume, frequency, 64), output.Started[0].Settings);
    }

    [Fact]
    public void EightSoundsAtOnceTest()
    {
        var (mixer, output) = Build();
        for (int i = 1; i <= 10; i++)
            mixer.Play(Sample(i), i, 0, 0, 0);
        mixer.Update();
        Assert.Equal(Enumerable.Range(1, 8).Reverse(), output.Playing.Select(x => (int)x.Id.Id)); // The last two have no place

        output.Started[3].IsPlaying = false;
        mixer.Update();
        mixer.Play(Sample(11), 1, 0, 0, 0);
        mixer.Update();
        Assert.Equal(8, output.Playing.Count());
        Assert.Contains(output.Playing, x => x.Id == Sample(11));
    }

    [Fact]
    public void TheTwelveMostImportantOnesAreHeardTest()
    {
        var (mixer, output) = Build();
        for (int i = 1; i <= 14; i++)
            mixer.AddLocated(Sample(i), 40 + i, 0, 100, 0, 0, 0);
        mixer.Update();
        Assert.Equal(Enumerable.Range(3, 12).Reverse(), output.Playing.Select(x => (int)x.Id.Id));

        mixer.Play(Sample(50), 43, 0, 0, 0); // As important as number 3, which stays because it was there before
        mixer.Update();
        Assert.DoesNotContain(output.Playing, x => x.Id == Sample(50));

        mixer.Play(Sample(51), 44, 0, 0, 0);
        mixer.Update();
        Assert.Contains(output.Playing, x => x.Id == Sample(51));
        Assert.DoesNotContain(output.Playing, x => x.Id == Sample(3));
    }

    [Theory]
    [InlineData(0, 0, 0, 100, 64)]
    [InlineData(5, 0, 0, 75, 96)] // East
    [InlineData(-5, 0, 0, 75, 32)]
    [InlineData(0, 10, 0, 50, 64)]
    [InlineData(15, 0, 0, 25, 127)] // All on the right
    [InlineData(5, 0, 180, 75, 32)] // The party looks south, what is in the east is on its left
    [InlineData(0, -5, 270, 75, 96)] // It looks west, the north is on its right
    public void DistanceAndDirectionTest(float x, float y, float angle, int volume, int pan)
    {
        var (mixer, output) = Build();
        (mixer.ListenerX, mixer.ListenerY, mixer.ListenerAngle) = (30, 40, angle * MathF.PI / 180);
        mixer.AddLocated(Sample(1), 100, 100, 100, 0, 30 + x, 40 + y);
        mixer.Update();
        var settings = Assert.Single(output.Playing).Settings;
        Assert.Equal(volume, settings.Volume);
        Assert.InRange(settings.Pan, pan - 1, pan + 1);
    }

    [Fact]
    public void OutOfRangeTest()
    {
        var (mixer, output) = Build();
        mixer.ListenerX = 0;
        int sound = mixer.AddLocated(Sample(1), 100, 100, 100, 0, 20, 0);
        mixer.Update();
        Assert.Empty(output.Playing);

        mixer.ListenerX = 1;
        mixer.Update();
        Assert.Equal(5, Assert.Single(output.Playing).Settings.Volume);
        Assert.True(output.Started[0].IsLooping);

        mixer.MoveLocated(sound, 11, 0);
        mixer.Update();
        Assert.Equal(50, Assert.Single(output.Playing).Settings.Volume); // Still the same one, it doesn't begin again

        mixer.ListenerX = -9;
        mixer.Update();
        Assert.Empty(output.Playing);
        Assert.Single(output.Started);
    }

    /// <summary>One that comes and goes is started again by chance, about once per second there is a chance</summary>
    [Fact]
    public void ProbabilityTest()
    {
        var (mixer, output) = Build(60, 50); // 60 is too much, 50 is enough
        mixer.AddLocated(Sample(1), 100, 100, 50, 0, 0, 0);
        mixer.Update();
        Assert.False(Assert.Single(output.Started).IsLooping);
        output.Started[0].IsPlaying = false;

        for (int i = 1; i < 2 * SoundMixer.UpdatesPerRestart - 1; i++)
            mixer.Update();
        Assert.Single(output.Started);
        mixer.Update();
        mixer.Update();
        Assert.Equal(2, output.Started.Count);
    }

    [Fact]
    public void OnceTest()
    {
        var (mixer, output) = Build();
        mixer.AddLocated(Sample(1), 100, 100, 0, 0, 0, 0);
        mixer.Update();
        output.Started[0].IsPlaying = false;
        for (int i = 0; i < 100; i++)
            mixer.Update();
        Assert.Single(output.Started);
    }

    [Fact]
    public void PlaceBecomesSilentTest()
    {
        var (mixer, output) = Build();
        mixer.AddLocated(Sample(1), 100, 100, 100, 0, 3.5f, 4.5f);
        mixer.AddLocated(Sample(2), 100, 100, 100, 0, 3.5f, 5.5f);
        mixer.Update();
        mixer.RemoveLocatedAt(3.5f, 4.5f);
        mixer.Update();
        Assert.Equal(Sample(2), Assert.Single(output.Playing).Id);
    }

    [Fact]
    public void FightTest()
    {
        var (mixer, output) = Build();
        mixer.AddLocated(Sample(1), 100, 100, 100, 0, 0, 0);
        mixer.Play(Sample(2), 100, 100, 0, 0);
        mixer.Update();
        mixer.LocatedOn = false;
        mixer.Update();
        Assert.Equal(Sample(2), Assert.Single(output.Playing).Id);
        mixer.LocatedOn = true;
        mixer.Update();
        Assert.Equal(2, output.Playing.Count());
    }

    [Fact]
    public void SwitchedOffTest()
    {
        var (mixer, output) = Build();
        mixer.AddLocated(Sample(1), 100, 100, 100, 0, 0, 0);
        mixer.Play(Sample(2), 100, 100, 0, 0);
        mixer.Update();
        mixer.SwitchEffects(false);
        Assert.Empty(output.Playing);
        mixer.Play(Sample(3), 100, 100, 0, 0); // Is lost
        mixer.Update();
        Assert.Empty(output.Playing);
        mixer.SwitchEffects(true);
        mixer.Update();
        Assert.Equal(Sample(1), Assert.Single(output.Playing).Id); // Only what belongs to a place comes back
    }

    [Theory]
    [InlineData(127, 64, 1, 1)]
    [InlineData(127, 0, 1, 0)]
    [InlineData(127, 127, 0, 1)]
    [InlineData(127, 32, 1, 0.508f)]
    [InlineData(0, 64, 0, 0)]
    public void SidesTest(int volume, int pan, float left, float right)
    {
        var gains = new SoundSettings(volume, 11000, pan).Gains;
        Assert.Equal(left, gains.Left, 2);
        Assert.Equal(right, gains.Right, 2);
    }

    /// <summary>Loudness of the original in decibels, recorded with the volumes 127, 64 and 32</summary>
    [Theory]
    [InlineData(127, 0, 0, 0)]
    [InlineData(64, -15.5f, -12.0f, -6.0f)]
    [InlineData(32, -22.6f, -24.0f, -12.0f)]
    public void VolumesOfTheOptionsTest(int volume, float music, float ambient, float sounds)
    {
        static float Decibels(float gain) => 20 * System.MathF.Log10(gain);
        Assert.Equal(music, Decibels(VolumeLaw.Music(volume)), 0.7f);
        Assert.Equal(ambient, Decibels(VolumeLaw.AmbientSongs(volume)), 0.4f);
        Assert.Equal(sounds, Decibels(VolumeLaw.Sounds(volume)), 0.4f);
        Assert.Equal(0, VolumeLaw.Music(0));
        Assert.Equal(0, VolumeLaw.AmbientSongs(0));
    }
}
