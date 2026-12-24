using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Veldrid.Audio;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Audio;
using UAlbion.Game.Events;

namespace UAlbion.Game.Veldrid.Audio;

/// <summary>
/// Sends songs, samples and films to the sound device. What is to be heard is decided by <see cref="SoundSystem"/>.
/// </summary>
public sealed class AudioManager : GameServiceComponent<ISoundOutput>, IAudioManager, ISoundOutput, IDisposable
{
    enum ChannelKind { Sound, AmbientSong, Film }

    sealed class Channel(AudioManager manager, TwoSidedAudioSource source, string name, int bufferRate, ChannelKind kind) : ISoundChannel
    {
        public string Name { get; } = name;
        public SoundSettings Settings { get; private set; }
        public bool IsStopped { get; private set; }

        public bool IsPlaying
        {
            get
            {
                lock (manager._syncRoot)
                    return !IsStopped && source.IsPlaying;
            }
        }

        public void Play(SoundSettings settings, bool isLooping)
        {
            source.Looping = isLooping;
            Change(settings);
            source.Play();
        }

        public void Change(SoundSettings settings)
        {
            lock (manager._syncRoot)
            {
                if (IsStopped)
                    return;

                Settings = settings;
                var (left, right) = settings.Gains;
                float gain = kind switch
                {
                    ChannelKind.Film => 1,
                    ChannelKind.AmbientSong => manager._ambientGain,
                    _ => manager._effectGain
                };
                source.SetVolume(left * gain, right * gain);
                source.Pitch = (float)settings.Frequency / bufferRate;
            }
        }

        public void Stop()
        {
            lock (manager._syncRoot)
            {
                if (IsStopped)
                    return;

                IsStopped = true;
                source.Dispose();
                manager._channels.Remove(this);
            }
        }
    }

    const int DefaultSampleRate = 11025;
    const double LongestPause = 0.25; // Seconds. After a longer one the ambient song doesn't try to catch up
    readonly Dictionary<ISample, AudioBuffer> _buffers = [];
    readonly List<Channel> _channels = [];
    readonly ManualResetEvent _doneEvent = new(false);
    readonly AudioDevice _device;
    readonly Lock _syncRoot = new();
    readonly SongSlot _song;
    readonly SongSlot _jingle;

    AmbientSongPlayer _ambient;
    SongId _ambientId;
    Thread _thread;
    float _musicGain = 1.0f;
    float _effectGain = 1.0f;
    float _ambientGain = 1.0f;
    bool _isPaused;

    /// <summary>A song that is being played on the emulated synthesizer</summary>
    sealed class SongSlot(AudioManager manager, bool isLooping)
    {
        StreamingAudioSource _source;
        AlbionMusicGenerator _generator;
        public SongId Id => _generator?.SongId ?? SongId.None;

        public void Play(SongId id)
        {
            Stop();
            if (id.IsNone)
                return;

            _generator = manager.AttachChild(new AlbionMusicGenerator(id, isLooping));
            _source = manager._device.CreateStreamingSource(_generator);
            _source.Volume = manager._musicGain;
            _source.Looping = false; // Looping is the responsibility of the generator
            _source.SourceRelative = true;
            if (!manager._isPaused)
                _source.Play();
        }

        public void Stop()
        {
            if (_source == null)
                return;

            _source.Stop();
            _source.Dispose();
            _generator.Remove();
            _source = null;
            _generator = null;
        }

        public void Update()
        {
            if (!manager._isPaused)
                _source?.CycleBuffers(); // Behind the end of a jingle there is silence
        }

        public void SetPause(bool isPaused)
        {
            if (isPaused) _source?.Pause();
            else _source?.Play();
        }

        public void UpdateVolume()
        {
            if (_source != null)
                _source.Volume = manager._musicGain;
        }
    }

    public AudioManager()
    {
        On<SetMusicVolumeEvent>(e => SetVolumes(e.Value, null));
        On<SetFxVolumeEvent>(e => SetVolumes(null, e.Value));

        _device = new AudioDevice();
        _song = new SongSlot(this, true);
        _jingle = new SongSlot(this, false);
    }

    void SetVolumes(int? music, int? effects)
    {
        lock (_syncRoot)
        {
            if (music.HasValue)
            {
                _musicGain = VolumeLaw.Music(music.Value);
                _song.UpdateVolume();
                _jingle.UpdateVolume();
            }

            if (effects.HasValue)
            {
                _effectGain = VolumeLaw.Sounds(effects.Value);
                _ambientGain = VolumeLaw.AmbientSongs(effects.Value);
                foreach (var channel in _channels)
                    channel.Change(channel.Settings);
            }
        }
    }

    protected override void Subscribed()
    {
        Exchange.Register<IAudioManager>(this);
        SetVolumes(ReadVar(V.User.Audio.MusicVolume), ReadVar(V.User.Audio.FxVolume));
        _doneEvent.Reset();
        _thread = new Thread(AudioThread) { IsBackground = true, Name = "Audio", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        base.Subscribed();
    }

    protected override void Unsubscribed()
    {
        _doneEvent.Set();
        _thread?.Join(1000);
        _thread = null;
        StopAll();
        Exchange.Unregister(typeof(IAudioManager), this);
        base.Unsubscribed();
    }

    AudioBuffer GetBuffer(ISample sample)
    {
        if (_buffers.TryGetValue(sample, out var buffer))
            return buffer;

        int rate = sample.SampleRate == -1 ? DefaultSampleRate : sample.SampleRate;
        buffer = sample.Samples.Length == 0 ? null : _device.CreateBuffer(sample.Samples, rate);
        _buffers[sample] = buffer;
        return buffer;
    }

    Channel Play(ISample sample, string name, SoundSettings settings, bool isLooping, ChannelKind kind = ChannelKind.Sound)
    {
        lock (_syncRoot)
        {
            if (GetBuffer(sample) is not { } buffer)
                return null;

            var channel = new Channel(this, _device.CreateTwoSidedSource(buffer), name, buffer.SamplingRate, kind);
            _channels.Add(channel);
            channel.Play(settings, isLooping);
            return channel;
        }
    }

    public ISoundChannel PlaySample(SampleId id, SoundSettings settings, bool isLooping)
    {
        var sample = Assets.LoadSample(id);
        if (sample != null)
            return Play(sample, id.ToString(), settings, isLooping);

        Error($"Could not load audio sample {id.Id}: {id}");
        return null;
    }

    public ISoundChannel PlayFilm(ISample sound)
    {
        ArgumentNullException.ThrowIfNull(sound);
        return Play(sound, "Film", new SoundSettings(SoundSettings.Maximum, sound.SampleRate, SoundSettings.Centre), false, ChannelKind.Film);
    }

    public void PlaySong(SongId id)
    {
        Info($"Song {id}");
        lock (_syncRoot)
            _song.Play(id);
    }

    public void PlayJingle(SongId id)
    {
        lock (_syncRoot)
            _jingle.Play(id);
    }

    public void PlayAmbientSong(SongId id)
    {
        Info($"Ambient song {id}");
        AmbientSongPlayer player = null;
        if (!id.IsNone)
        {
            // The library with the recordings has the same number. Songs without one stay silent here.
            var waves = Assets.LoadWaveLib(new WaveLibraryId(AssetType.WaveLibrary, id.Id));
            var song = waves == null ? null : Assets.LoadSong(id);
            if (song != null)
                player = new AmbientSongPlayer(XMidiSequence.Load(song), waves, (wave, settings) => Play(wave, $"{id}:{((WaveLibSample)wave).Instrument}", settings, false, ChannelKind.AmbientSong));
        }

        lock (_syncRoot)
        {
            _ambient?.Stop();
            _ambient = player;
            _ambientId = id;
        }
    }

    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            lock (_syncRoot)
            {
                if (_isPaused == value)
                    return;

                _isPaused = value;
                _song.SetPause(value);
                _jingle.SetPause(value);
                if (value)
                    _ambient?.Stop();
            }
        }
    }

    void StopAll()
    {
        lock (_syncRoot)
        {
            _ambient?.Stop();
            _ambient = null;
            _song.Stop();
            _jingle.Stop();
            foreach (var channel in _channels.ToList())
                channel.Stop();
            foreach (var buffer in _buffers.Values)
                buffer?.Dispose();
            _buffers.Clear();
        }
    }

    void AudioThread()
    {
        long last = Stopwatch.GetTimestamp();
        while (!_doneEvent.WaitOne((int)(ReadVar(V.Game.Audio.PollIntervalSeconds) * 1000)))
        {
            long now = Stopwatch.GetTimestamp(); // Nothing may be rounded off here, or the songs run too slowly
            double elapsed = Math.Min(Stopwatch.GetElapsedTime(last, now).TotalSeconds, LongestPause);
            last = now;
            lock (_syncRoot)
            {
                _song.Update();
                _jingle.Update();
                if (!_isPaused)
                    _ambient?.Advance(elapsed);
            }
        }
    }

    public IList<string> ActiveSounds
    {
        get
        {
            lock (_syncRoot)
            {
                var result = _channels.Select(x => $"{x.Name} volume {x.Settings.Volume} frequency {x.Settings.Frequency} pan {x.Settings.Pan}").ToList();
                result.Insert(0, $"song {_song.Id} ambient {_ambientId} jingle {_jingle.Id}{(_isPaused ? " paused" : "")}");
                return result;
            }
        }
    }

    public void Dispose()
    {
        _doneEvent.Dispose();
        StopAll();
        _device.Dispose();
    }
}
