using System;
using SerdesNet;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Ids;

namespace UAlbion.Formats.MapEvents;

/// <summary>The order of the parts is the one in the scripts of the original, which leave out the last one</summary>
[Event("sound", "Play a sound sample")] // USED IN SCRIPT
public class SoundEvent : MapEvent, ISoundEvent
{
    SoundEvent() { }
    public SoundEvent(
        SampleId soundId,
        byte priority,
        byte volume,
        byte restartProbability,
        ushort frequencyOverride,
        SoundMode mode)
    {
        SoundId = soundId;
        Priority = priority;
        Volume = volume;
        RestartProbability = restartProbability;
        FrequencyOverride = frequencyOverride;
        Mode = mode;
    }

    public static SoundEvent Serdes(SoundEvent e, AssetMapping mapping, ISerdes s)
    {
        ArgumentNullException.ThrowIfNull(s);
        e ??= new SoundEvent();
        e.Mode = s.EnumU8(nameof(Mode), e.Mode);
        e.SoundId = SampleId.SerdesU8(nameof(SoundId), e.SoundId, mapping, s);
        e.Priority = s.UInt8(nameof(Priority), e.Priority);
        e.Volume = s.UInt8(nameof(Volume), e.Volume);
        e.RestartProbability = s.UInt8(nameof(RestartProbability), e.RestartProbability);
        e.FrequencyOverride = s.UInt16(nameof(FrequencyOverride), e.FrequencyOverride);
        int zeroed = s.UInt16(null, 0);
        s.Assert(e.Priority <= 100, "SoundEvent: Expected priority to be <= 100");
        s.Assert(e.Volume <= 150, "SoundEvent: Expected volume to be <= 150");
        s.Assert(e.RestartProbability <= 102, "SoundEvent: Expected restart probability to be <= 102");
        s.Assert(zeroed == 0, "SoundEvent: Expected field 8 to be 0");
        return e;
    }

    [EventPart("sound")] public SampleId SoundId { get; private set; } // [0..78], 153. With SoundMode.MapMusic it's the number of the music
    [EventPart("priority")] public byte Priority { get; private set; } // [0..100] (multiples of 5)
    [EventPart("vol")] public byte Volume { get; private set; } // [0..150], 0 = 100
    [EventPart("restart_prob")] public byte RestartProbability { get; private set; } // [0..100]
    [EventPart("freq")] public ushort FrequencyOverride { get; private set; } // 0,8, [5..22]*1000
    [EventPart("mode", true, SoundMode.GlobalOneShot)] public SoundMode Mode { get; private set; }

    public override MapEventType EventType => MapEventType.Sound;
}

[Event("sound_effect", "Play a sound sample")] // USED IN SCRIPT
public class SoundEffectEvent(
    SampleId soundId,
    byte priority,
    byte volume,
    byte restartProbability,
    ushort frequencyOverride,
    SoundMode mode)
    : Event, ISoundEvent
{
    [EventPart("sound")] public SampleId SoundId { get; } = soundId;
    [EventPart("priority")] public byte Priority { get; } = priority;
    [EventPart("vol")] public byte Volume { get; } = volume;
    [EventPart("restart_prob")] public byte RestartProbability { get; } = restartProbability;
    [EventPart("freq")] public ushort FrequencyOverride { get; } = frequencyOverride;
    [EventPart("mode", true, SoundMode.GlobalOneShot)] public SoundMode Mode { get; } = mode;
}
