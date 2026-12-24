using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Audio;

/// <summary>How a sound is played</summary>
/// <param name="Volume">0..127</param>
/// <param name="Frequency">Samples per second</param>
/// <param name="Pan">0 = left, 64 = in the middle, 127 = right</param>
public readonly record struct SoundSettings(int Volume, int Frequency, int Pan)
{
    public const int Centre = 64;
    public const int Maximum = 127;

    /// <summary>
    /// How loud it is on each side, 0..1. In the middle both sides have the full volume, on its way to one side the sound only
    /// disappears from the other one.
    /// </summary>
    public (float Left, float Right) Gains
    {
        get
        {
            float volume = System.Math.Clamp(Volume, 0, Maximum) / (float)Maximum;
            return (volume * System.Math.Min(1.0f, (Maximum - Pan) / 63.0f), volume * System.Math.Min(1.0f, Pan / 63.0f));
        }
    }
}

/// <summary>A sample that is being played</summary>
public interface ISoundChannel
{
    bool IsPlaying { get; }
    void Change(SoundSettings settings);
#pragma warning disable CA1716 // A keyword of Visual Basic, which is not a concern
    void Stop();
#pragma warning restore CA1716
}

/// <summary>The part of the sound system that talks to the hardware</summary>
public interface ISoundOutput
{
    /// <summary>Null if the sample can't be played</summary>
    ISoundChannel PlaySample(SampleId id, SoundSettings settings, bool isLooping);

    /// <summary>The sound of a film, from its beginning</summary>
    ISoundChannel PlayFilm(ISample sound);

    /// <summary>Songs go on until another one is played. None = silence</summary>
    void PlaySong(SongId id);
    void PlayAmbientSong(SongId id);
    void PlayJingle(SongId id);

    /// <summary>Songs stand still, and go on at the same place afterwards</summary>
    bool IsPaused { get; set; }
}
