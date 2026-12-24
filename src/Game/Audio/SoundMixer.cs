using System;
using System.Collections.Generic;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Audio;

/// <summary>
/// Decides which sounds are heard, how loud and from which side (SOUND.C of the original). Eight sounds can be started by the game itself,
/// 64 more belong to places and people of the map. The twelve most important ones of them all are heard.
/// </summary>
public class SoundMixer(ISoundOutput output, IRandom random)
{
    public const int MaxChannels = 12;
    public const int MaxEffects = 8;
    public const int MaxLocated = 64;
    public const int DefaultVolume = 100;
    public const int DefaultFrequency = 11000;
    public const int Forever = 100;

    /// <summary>Sounds that come and go by chance are only asked every so many updates, about once per second</summary>
    public const int UpdatesPerRestart = 21;

    enum State { Free, Waiting, Playing, Stopped }

    sealed class Sound
    {
        public State State;
        public SampleId Id;
        public int Priority;
        public SoundSettings Settings;
        public bool IsLooping;
        public ISoundChannel Channel;

        // Only for sounds that have a place
        public int InitialPriority;
        public int InitialVolume;
        public int Probability;
        public float X;
        public float Y;
    }

    readonly Sound[] _effects = Create(MaxEffects);
    readonly Sound[] _located = Create(MaxLocated);
    readonly List<Sound> _active = [];
    int _restartCounter;

    static Sound[] Create(int count)
    {
        var result = new Sound[count];
        for (int i = 0; i < count; i++)
            result[i] = new Sound();
        return result;
    }

    /// <summary>Without them nothing but the music is heard</summary>
    public bool EffectsOn { get; private set; } = true;

    /// <summary>The sounds of places are silent during a fight</summary>
    public bool LocatedOn { get; set; } = true;

    /// <summary>Where the party is, in the same units as the places of sounds</summary>
    public float ListenerX { get; set; }
    public float ListenerY { get; set; }

    /// <summary>In radians, clockwise from the north</summary>
    public float ListenerAngle { get; set; }

    /// <summary>From this distance on nothing is heard</summary>
    public float Range { get; set; } = 1;

    /// <param name="variability">How much volume and frequency are changed by chance</param>
    public void Play(SampleId id, int priority, int volume, int variability, int frequency)
    {
        if (!EffectsOn || Array.Find(_effects, x => x.State == State.Free) is not { } sound)
            return;

        if (volume == 0) volume = DefaultVolume;
        if (frequency == 0) frequency = DefaultFrequency;
        if (variability != 0)
        {
            int deviation = 50 * variability;
            volume = Math.Clamp(volume + (random.Generate(2 * deviation) - deviation) / 100, 0, SoundSettings.Maximum);
            frequency = Math.Clamp(frequency + (random.Generate(2 * deviation) - deviation) / 100, 1000, 44100);
        }

        sound.Id = id;
        sound.Priority = priority;
        sound.IsLooping = false;
        sound.Settings = new SoundSettings(volume, frequency, SoundSettings.Centre);
        sound.State = State.Waiting;
    }

    /// <param name="probability">0 = only once, 100 = without a break, otherwise it starts again by chance</param>
    /// <returns>The number of the sound or -1 if there are too many</returns>
    public int AddLocated(SampleId id, int priority, int volume, int probability, int frequency, float x, float y)
    {
        int index = Array.FindIndex(_located, x => x.State == State.Free);
        if (index < 0)
            return -1;

        var sound = _located[index];
        if (volume == 0) volume = DefaultVolume;
        if (frequency == 0) frequency = DefaultFrequency;
        sound.Id = id;
        sound.Priority = sound.InitialPriority = priority;
        sound.InitialVolume = volume;
        sound.IsLooping = probability == Forever;
        sound.Probability = probability;
        sound.Settings = new SoundSettings(volume, frequency, SoundSettings.Centre);
        (sound.X, sound.Y) = (x, y);
        sound.State = State.Waiting;
        return index;
    }

    public void MoveLocated(int index, float x, float y)
    {
        if (index is >= 0 and < MaxLocated)
            (_located[index].X, _located[index].Y) = (x, y);
    }

    public void RemoveLocated(int index)
    {
        if (index is >= 0 and < MaxLocated)
            Delete(_located[index]);
    }

    public void RemoveLocatedAt(float x, float y)
    {
        foreach (var sound in _located)
            if (sound.State != State.Free && sound.X == x && sound.Y == y)
                Delete(sound);
    }

    public void ClearLocated()
    {
        foreach (var sound in _located)
            Delete(sound);
    }

    public void SwitchEffects(bool on)
    {
        if (on == EffectsOn)
            return;

        EffectsOn = on;
        if (on)
            return;

        foreach (var sound in _effects)
            Delete(sound);

        foreach (var sound in _located) // They may go on later
            if (sound.State != State.Free)
                Stop(sound);
    }

    /// <summary>To be called about twenty times per second</summary>
    public void Update()
    {
        if (!EffectsOn)
            return;

        foreach (var sound in _effects)
        {
            StopIfOver(sound);
            if (sound.State == State.Stopped)
                Delete(sound);
        }

        foreach (var sound in _located)
            StopIfOver(sound);

        _active.Clear();
        foreach (var sound in _effects)
            if (sound.State != State.Free)
                _active.Add(sound);

        if (LocatedOn)
        {
            UpdateLocated();
            foreach (var sound in _located)
                if (sound.State is State.Waiting or State.Playing)
                    _active.Add(sound);
        }
        else
        {
            foreach (var sound in _located)
                if (sound.State == State.Playing)
                    Stop(sound);
        }

        SortByImportance();
        for (int i = MaxChannels; i < _active.Count; i++)
            if (_active[i].State == State.Playing)
                Stop(_active[i]);

        for (int i = 0; i < _active.Count && i < MaxChannels; i++)
        {
            var sound = _active[i];
            if (sound.State == State.Playing)
            {
                sound.Channel.Change(sound.Settings);
                continue;
            }

            sound.Channel = output.PlaySample(sound.Id, sound.Settings, sound.IsLooping);
            sound.State = sound.Channel == null ? State.Stopped : State.Playing;
        }
    }

    void SortByImportance()
    {
        // Sounds that are already playing come first among equals, and the order of the others stays the same
        for (int i = 1; i < _active.Count; i++)
        {
            var sound = _active[i];
            int j = i;
            for (; j > 0 && IsBefore(sound, _active[j - 1]); j--)
                _active[j] = _active[j - 1];
            _active[j] = sound;
        }

        static bool IsBefore(Sound a, Sound b) =>
            a.Priority > b.Priority || a.Priority == b.Priority && a.State == State.Playing && b.State != State.Playing;
    }

    void UpdateLocated()
    {
        _restartCounter = _restartCounter < UpdatesPerRestart - 1 ? _restartCounter + 1 : 0;
        foreach (var sound in _located)
        {
            if (sound.State == State.Free)
                continue;

            if (sound.State == State.Stopped)
            {
                if (sound.Probability == 0)
                {
                    Delete(sound);
                    continue;
                }

                if (sound.Probability < Forever && (_restartCounter != 0 || random.Generate(100) > sound.Probability))
                    continue;
            }

            float x = sound.X - ListenerX;
            float y = sound.Y - ListenerY;
            float distance = MathF.Sqrt(x * x + y * y);
            if (distance >= Range)
            {
                Stop(sound);
                continue;
            }

            int nearness = 100 - (int)(distance * 100 / Range);
            float right = x * MathF.Cos(ListenerAngle) + y * MathF.Sin(ListenerAngle);
            sound.Priority = sound.InitialPriority * nearness / 100;
            sound.Settings = sound.Settings with
            {
                Volume = sound.InitialVolume * nearness / 100,
                Pan = Math.Clamp(SoundSettings.Centre + (int)(right * 128 / Range), 0, SoundSettings.Maximum)
            };

            if (sound.State == State.Stopped)
                sound.State = State.Waiting;
        }
    }

    static void StopIfOver(Sound sound)
    {
        if (sound.State == State.Playing && !sound.Channel.IsPlaying)
            Stop(sound);
    }

    static void Stop(Sound sound)
    {
        sound.Channel?.Stop();
        sound.Channel = null;
        sound.State = State.Stopped;
    }

    static void Delete(Sound sound)
    {
        if (sound.State != State.Free)
            Stop(sound);
        sound.State = State.Free;
    }
}
