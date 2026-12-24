using System;
using System.Collections.Generic;
using UAlbion.Formats.Assets;

namespace UAlbion.Game.Audio;

/// <summary>
/// Plays the songs whose instruments are recorded sounds (birds, wind, machines). Each has a library with these recordings.
/// </summary>
public sealed class AmbientSongPlayer
{
    public const int MaxVoices = 4; // SOUND_Play_ambient_song
    const int Channels = 16;
    const int Volume = 7; // Controllers
    const int Pan = 10;
    const int Expression = 11;
    const int NoBend = 8192;

    sealed class Voice
    {
        public ISoundChannel Sound;
        public int Channel, Key, Velocity, Root, Rate;
    }

    struct ChannelState
    {
        public int Program, Volume, Pan, Expression, Bend;
    }

    readonly XMidiSequence _song;
    readonly WaveLib _waves;
    readonly Func<ISample, SoundSettings, ISoundChannel> _play;
    readonly ChannelState[] _channels = new ChannelState[Channels];
    readonly List<Voice> _voices = []; // The oldest one first
    double _time;
    int _next;

    public AmbientSongPlayer(XMidiSequence song, WaveLib waves, Func<ISample, SoundSettings, ISoundChannel> play)
    {
        _song = song ?? throw new ArgumentNullException(nameof(song));
        _waves = waves ?? throw new ArgumentNullException(nameof(waves));
        _play = play ?? throw new ArgumentNullException(nameof(play));
        for (int i = 0; i < Channels; i++)
            _channels[i] = new ChannelState { Volume = SoundSettings.Maximum, Pan = SoundSettings.Centre, Expression = SoundSettings.Maximum, Bend = NoBend };
    }

    public void Advance(double seconds)
    {
        _time += seconds * XMidiSequence.TicksPerSecond;
        while (_song.Events.Count > 0)
        {
            while (_next < _song.Events.Count && _song.Events[_next].Time <= _time)
                Handle(_song.Events[_next++]);

            if (_next < _song.Events.Count || _time < _song.Length || _song.Length <= 0)
                break;

            (_time, _next) = (_time - _song.Length, 0); // From the beginning again
        }

        _voices.RemoveAll(x => !x.Sound.IsPlaying);
    }

    public void Stop()
    {
        foreach (var voice in _voices)
            voice.Sound.Stop();
        _voices.Clear();
    }

    void Handle(XMidiEvent e)
    {
        ref var channel = ref _channels[e.Channel];
        switch (e.Type)
        {
            case XMidiEventType.Program: channel.Program = e.A; break;
            case XMidiEventType.PitchBend: channel.Bend = e.A; Change(e.Channel); break;
            case XMidiEventType.Controller:
                switch (e.A)
                {
                    case Volume: channel.Volume = e.B; Change(e.Channel); break;
                    case Pan: channel.Pan = e.B; Change(e.Channel); break;
                    case Expression: channel.Expression = e.B; Change(e.Channel); break;
                }
                break;

            case XMidiEventType.NoteOn: Start(e); break;
            case XMidiEventType.NoteOff:
                foreach (var voice in _voices)
                    if (voice.Channel == e.Channel && voice.Key == e.A)
                        voice.Sound.Stop();
                _voices.RemoveAll(x => x.Channel == e.Channel && x.Key == e.A);
                break;
        }
    }

    void Start(XMidiEvent e)
    {
        // Some instruments have several recordings. The original always takes the first one, even if another one was made for this key
        int program = _channels[e.Channel].Program;
        var wave = Array.Find(_waves.Samples, x => x is { Active: true } && x.Samples.Length > 0 && x.Instrument == program);
        if (wave == null) // Music, not for us
            return;

        _voices.RemoveAll(x => !x.Sound.IsPlaying);
        if (_voices.Count >= MaxVoices)
        {
            _voices[0].Sound.Stop();
            _voices.RemoveAt(0);
        }

        var voice = new Voice { Channel = e.Channel, Key = e.A, Velocity = e.B, Root = wave.Type, Rate = wave.SampleRate == -1 ? 11025 : wave.SampleRate };
        voice.Sound = _play(wave, GetSettings(voice));
        if (voice.Sound != null)
            _voices.Add(voice);
    }

    void Change(int channel)
    {
        foreach (var voice in _voices)
            if (voice.Channel == channel)
                voice.Sound.Change(GetSettings(voice));
    }

    SoundSettings GetSettings(Voice voice)
    {
        ref var channel = ref _channels[voice.Channel];
        double halfTones = voice.Key - voice.Root + 2.0 * (channel.Bend - NoBend) / NoBend;
        return new SoundSettings(
            channel.Volume * channel.Expression * voice.Velocity / (127 * 127),
            (int)Math.Round(voice.Rate * Math.Pow(2, halfTones / 12)),
            channel.Pan);
    }
}
