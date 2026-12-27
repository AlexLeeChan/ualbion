using UAlbion.Formats.Ids;

namespace UAlbion.Formats.MapEvents;

public interface ISoundEvent
{
    SampleId SoundId { get; }

    /// <summary>If there are more than twelve sounds at once, those with the lowest priority aren't heard</summary>
    byte Priority { get; }

    /// <summary>0..127, 0 stands for 100</summary>
    byte Volume { get; }

    /// <summary>
    /// Sounds of places: 0 = plays once, 100 = goes on without a break, anything between = begins again by chance.
    /// Other sounds: how much volume and sampling rate vary by chance.
    /// </summary>
    byte RestartProbability { get; }

    /// <summary>Samples per second, 0 stands for 11000</summary>
    ushort FrequencyOverride { get; }
    SoundMode Mode { get; }
}
