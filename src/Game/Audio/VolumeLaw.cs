using System;

namespace UAlbion.Game.Audio;

/// <summary>
/// What the two volumes of the options, 0..127, do to the loudness. Measured with recordings of the original:
/// a half is a quarter of the amplitude for ambient songs (the volume of the song and the one of all digital sounds are both set)
/// and a sixth for music, as the synthesizer counts in decibels.
/// </summary>
public static class VolumeLaw
{
    const float MusicRange = 30.7f; // Decibels between the lowest and the highest volume

    public static float Sounds(int volume) => Math.Clamp(volume, 0, SoundSettings.Maximum) / (float)SoundSettings.Maximum;
    public static float AmbientSongs(int volume) => Sounds(volume) * Sounds(volume);
    public static float Music(int volume) => volume <= 0 ? 0 : MathF.Pow(10, MusicRange / 20 * (Sounds(volume) - 1));
}
