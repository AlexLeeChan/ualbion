using System;
using ADLMidi.NET;
using UAlbion.Api;
using UAlbion.Core;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game;

/// <summary>
/// Plays a song on an emulated FM synthesizer with the instruments of the original. All songs were compared with recordings of the original,
/// see <see cref="GetVelocity"/> and <see cref="Gain"/>.
/// </summary>
public class AlbionMusicGenerator(SongId songId, bool isLooping = true) : GameComponent, IAudioGenerator
{
    const int Percussion = 127; // The bank with the drums
    const int SamplingRate = 44100; // See IAudioGenerator. The library takes 49716 if nothing is said: too slow and two notes too low

    /// <summary>The emulator is that much quieter than the original, compared with its sounds. The songs stay far below the limit</summary>
    const float Gain = 2.8f;

    MidiPlayer _player;

    public SongId SongId => songId;

    protected override void Subscribed()
    {
        if (_player != null)
            return;

        try { _player = AdlMidi.Init(SamplingRate); }
        catch (DllNotFoundException e) { Error($"DLL not found: {e.Message}"); }

        if (_player == null)
            return;

        var xmiBytes = Assets.LoadSong(songId);
        if ((xmiBytes?.Length ?? 0) == 0)
            return;

        var soundBanks = Assets.LoadSoundBanks();
        if (soundBanks is not GlobalTimbreLibrary timbreLibrary)
        {
            Error("AlbionMusicGenerator: Could not load sound banks");
            return;
        }

        _player.OpenBankData(BuildBank(timbreLibrary).GetRawWoplBytes(ApiUtil.Assert));
        _player.VolumeRangeModel = VolumeModel.NativeOpl3; // The volume of a note lowers the level of its operators in proportion

        // The library reads this format itself, but plays it 0.4 % too slowly and waits a second before it begins again
        _player.OpenData(XMidiSequence.Load(xmiBytes).ToMidi(GetVelocity));
        _player.SetLoopEnabled(isLooping);
    }

    /// <summary>The timbre library says which note a drum is played with. The conversion leaves that out.</summary>
    public static WoplFile BuildBank(GlobalTimbreLibrary timbreLibrary)
    {
        ArgumentNullException.ThrowIfNull(timbreLibrary);
        var bank = new WoplFile(timbreLibrary);
        foreach (var timbre in timbreLibrary.Data)
            if (timbre.MidiBankNumber == Percussion)
                bank.Percussion[0].Instruments[timbre.MidiPatchNumber].PercussionKeyNumber = timbre.Transpose;
        return bank;
    }

    /// <summary>The driver of the original only knows 16 velocities, and even the lowest one is fairly loud</summary>
    public static int GetVelocity(int velocity) => 82 + 3 * (velocity / 8);

    protected override void Unsubscribed()
    {
        _player?.Close();
        _player = null;
    }

    public int FillBuffer(Span<short> buffer)
    {
        int count = Math.Max(_player?.Play(buffer) ?? 0, 0);
        for (int i = 0; i < count; i++)
            buffer[i] = (short)Math.Clamp(buffer[i] * Gain, short.MinValue, short.MaxValue);

        buffer[count..].Clear(); // Otherwise the last part of a song that ends would be repeated
        return count;
    }
}
