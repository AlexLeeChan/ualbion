using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Audio;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>Which song and which sound is played</summary>
[Collection(GameDataCollection.Name)]
public class MusicTests(ITestOutputHelper output)
{
    /// <summary>The number that a map has is not that of a song</summary>
    [GameDataFact]
    public void MusicOfMapsTest()
    {
        var (game, sound) = SoundTestGame.Start();
        var table = game.Assets.LoadMapMusic();
        Assert.NotNull(table);
        Assert.True(table.TryGet(48, out int song, out int ambient));
        Assert.Equal((41, 28), (song, ambient)); // There is no song 48. Heard in the original

        var silent = new List<string>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
        {
            if (game.Assets.LoadMap(id) is not { } map || map.SongId.IsNone)
                continue;

            Assert.True(table.TryGet((int)map.SongId.Id, out song, out ambient), $"{id}: {map.SongId.Id}");
            if (song != 0 && !(game.Assets.LoadSong(new SongId(AssetType.Song, song))?.Length > 0)) silent.Add($"{id}: song {song}");
            if (ambient != 0 && game.Assets.LoadWaveLib(new WaveLibraryId(AssetType.WaveLibrary, ambient)) == null) silent.Add($"{id}: ambient {ambient}");
        }

        Assert.Empty(silent);

        // The same music goes on when the party goes to another map
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Run(0.2f);
        var first = sound.Log.Where(x => x.StartsWith("song", StringComparison.Ordinal) || x.StartsWith("ambient", StringComparison.Ordinal)).ToList();
        output.WriteLine(string.Join(", ", first));
        Assert.Equal(1, first.Count(x => x.StartsWith("song", StringComparison.Ordinal)));
    }

    [GameDataFact]
    public void MusicRulesTest()
    {
        var (game, sound) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        var system = (SoundSystem)game.Exchange.Resolve<ISoundSystem>();
        void Raise(IEvent e) { sound.Log.Clear(); game.Exchange.Raise(e, null); }

        Raise(new SongEvent(new SongId(AssetType.Song, 54))); // As in the script of the shuttle flight
        Assert.Equal((39, 5), ((int)system.Song.Id, (int)system.Ambient.Id));
        Raise(new SongEvent(new SongId(AssetType.Song, 54)));
        Assert.Empty(sound.Log); // Is already playing
        Raise(new AmbientEvent(SongId.None));
        Assert.Equal(["ambient 0"], sound.Log);

        int before = system.MapMusic;
        Raise(new SoundEvent(new SampleId(AssetType.Sample, 19), 0, 0, 0, 0, SoundMode.MapMusic));
        Assert.Equal((19, 19, 31), (system.MapMusic, (int)system.Song.Id, (int)system.Ambient.Id));
        Assert.NotEqual(19, before);

        Raise(new FightMusicEvent(true));
        Assert.Equal(["ambient 0", "song 26"], sound.Log);
        Raise(new FightMusicEvent(false));
        Assert.Equal(["song 19", "ambient 31"], sound.Log); // What the event has chosen, not what the map had at first

        Raise(new SoundEvent(new SampleId(AssetType.Sample, 45), 0, 0, 0, 0, SoundMode.Jingle));
        Assert.Equal(["jingle 45"], sound.Log);

        Raise(new GameOverMusicEvent());
        Assert.Equal(["song 43", "ambient 0"], sound.Log);
        Assert.False(system.Mixer.EffectsOn);
    }

    /// <summary>The sounds of places and people are silent during a fight, and come back however it ends</summary>
    [GameDataTheory]
    [InlineData("Victory")]
    [InlineData("Retreat")]
    [InlineData("PartyKilled")]
    [InlineData("another game")]
    public void PlacesAreHeardAgainAfterFightsTest(string end)
    {
        var (game, _) = SoundTestGame.Start("Map.215 161 71");
        var system = (SoundSystem)game.Exchange.Resolve<ISoundSystem>();
        Assert.True(system.Mixer.LocatedOn);
        _ = game.Exchange.RaiseA(new EncounterEvent(Base.MonsterGroup.TwoSanddiver1, Base.CombatBackground.Desert), null);
        game.Run(0.5f);
        Assert.False(system.Mixer.LocatedOn);

        if (Enum.TryParse<CombatResult>(end, out var result))
        {
            _ = game.Exchange.RaiseA(new EndCombatEvent(result), null);
            for (int i = 0; i < 150; i++) // The spoils, or the film of the defeat
            {
                game.Run(0.09f);
                game.Exchange.Raise(new DismissMessageEvent(), null);
            }
        }

        if (result is CombatResult.PartyKilled || end == "another game")
            game.Do("new_game Map.TorontoBegin 31 76");
        game.Run(0.5f);
        Assert.True(system.Mixer.LocatedOn);
        Assert.True(system.Mixer.EffectsOn);
    }

    /// <summary>In scripts the numbers behind the sound are priority, volume, variability and frequency</summary>
    [GameDataFact]
    public void SoundsOfScriptsTest()
    {
        var (game, sound) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        game.Run(0.2f);
        sound.Log.Clear();
        game.Exchange.Raise(Event.Parse("sound Sample.SparkingWires 80 30 0 16000", out _), null);
        game.Exchange.Raise(Event.Parse("sound_effect Sample.Healing 80 0 0 0", out _), null);
        game.Run(0.2f);
        Assert.Contains($"sample {(int)Base.Sample.SparkingWires} 30 16000", sound.Log);
        Assert.Contains($"sample {(int)Base.Sample.Healing} 100 11000", sound.Log);
    }
}
