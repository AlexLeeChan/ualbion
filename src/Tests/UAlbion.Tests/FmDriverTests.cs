using System;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The instruments of the songs</summary>
[Collection(GameDataCollection.Name)]
public class FmDriverTests
{
    /// <summary>Drums have a note of their own in the timbre library, whatever key plays them</summary>
    [GameDataFact]
    public void DrumsTest()
    {
        var library = (ADLMidi.NET.GlobalTimbreLibrary)HeadlessGame.LoadAssets().Resolve<IAssetManager>().LoadSoundBanks();
        var bank = AlbionMusicGenerator.BuildBank(library);
        var drums = library.Data.Where(x => x.MidiBankNumber == 127).ToList();
        Assert.True(drums.Count > 40);
        Assert.All(drums, x => Assert.Equal(x.Transpose, bank.Percussion[0].Instruments[x.MidiPatchNumber].PercussionKeyNumber));
        Assert.Contains(drums, x => x.Transpose != x.MidiPatchNumber);
        Assert.Equal((82, 97, 127), (AlbionMusicGenerator.GetVelocity(1), AlbionMusicGenerator.GetVelocity(47), AlbionMusicGenerator.GetVelocity(127)));
    }

    /// <summary>The song of the ending lasts as long as its notes say. The library has a sampling rate of its own that nobody uses</summary>
    [GameDataFact]
    public void PaceTest()
    {
        var exchange = HeadlessGame.LoadAssets();
        var id = new SongId(AssetType.Song, 44);
        var song = XMidiSequence.Load(exchange.Resolve<IAssetManager>().LoadSong(id));
        double lastNote = song.Events.Where(x => x.Type == XMidiEventType.NoteOff).Max(x => x.Time) / 120.0;
        var generator = new AlbionMusicGenerator(id, false);
        exchange.Attach(generator);
        var buffer = new short[8820]; // 0.1 s
        double heard = 0;
        for (int i = 0; i < 400; i++)
        {
            generator.FillBuffer(buffer);
            if (buffer.Any(x => Math.Abs((int)x) > 300))
                heard = (i + 1) / 10.0;
        }

        Assert.InRange(heard, lastNote - 0.5, lastNote + 1.5);
    }
}
