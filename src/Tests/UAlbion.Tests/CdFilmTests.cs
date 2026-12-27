using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UAlbion.Formats;
using UAlbion.Game;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The two films on the CD</summary>
[Collection(GameDataCollection.Name)]
public class CdFilmTests
{
    static bool HasFilms => File.Exists(Path.Combine(GameDataFactAttribute.BasePath, "ALBION", "CD", "VIDEO", "INTRO.SMK"));

    /// <summary>Every picture and the whole sound of both films were compared with what ffmpeg makes of them. This is the state in which they were equal</summary>
    [GameDataTheory]
    [InlineData(Base.Video.Intro, 320, 180, 1713, 171.3, 3777164, "CFBBE713F4CF627EAB1363E3690D4547")]
    [InlineData(Base.Video.Credits, 320, 200, 966, 96.6, 0, "BAB4B085A98C615C0F65C89A363BE794")]
    public void FilmsOfTheCdTest(Base.Video id, int width, int height, int frames, double seconds, int samples, string expected)
    {
        if (!HasFilms) return;
        var film = HeadlessGame.LoadAssets().Resolve<IAssetManager>().LoadFilm(id);
        Assert.Equal((width, height, frames), (film.Width, film.Height, film.FrameCount));
        Assert.Equal(seconds, film.DurationSeconds, 3);
        Assert.Equal(samples, film.DecodeAudio().Length);
        var player = film.Play();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        while (player.NextFrame())
            hash.AppendData(player.Pixels);
        Assert.Equal(expected, Convert.ToHexString(hash.GetHashAndReset()));
    }
}
