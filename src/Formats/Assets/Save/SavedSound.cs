using System;
using SerdesNet;

namespace UAlbion.Formats.Assets.Save;

/// <summary>
/// A sound that comes from a certain place on the map until the party leaves the map, e.g. a waterfall. They are
/// started by the event chains of the map, which don't run again when a game is loaded.
/// </summary>
public class SavedSound
{
    public const int SizeOnDisk = 35;
    const byte Waiting = 1; // To be started
    const ushort LoopFlag = 1;
    const ushort Always = 100; // Per cent
    const ushort DefaultVolume = 100;
    const ushort DefaultFrequency = 11025;
    const ushort CentrePosition = 64;

    public byte State { get; private set; } // 0 = unused
    public ushort Flags { get; private set; }
    public ushort CurrentPriority { get; private set; } // These four change with the distance of the party
    public ushort SampleNumber { get; private set; }
    public ushort CurrentVolume { get; private set; }
    public ushort Frequency { get; private set; }
    public ushort StereoPosition { get; private set; }
    public uint Handle { get; private set; } // Means nothing in a file
    public uint Length { get; private set; } // Same
    public ushort Priority { get; private set; }
    public ushort Volume { get; private set; }
    public ushort Probability { get; private set; }
    public int X { get; private set; } // In pixels on 2D maps, in cm on 3D maps
    public int Y { get; private set; }

    public bool IsUsed => State != 0 && SampleNumber != 0;

    public static SavedSound Build(int sample, byte priority, byte volume, byte probability, ushort frequency, int tileX, int tileY, int tileSize) => new()
    {
        State = Waiting,
        Flags = probability == Always ? LoopFlag : (ushort)0,
        SampleNumber = (ushort)sample,
        CurrentPriority = priority,
        Priority = priority,
        CurrentVolume = volume == 0 ? DefaultVolume : volume,
        Volume = volume == 0 ? DefaultVolume : volume,
        Probability = probability,
        Frequency = frequency == 0 ? DefaultFrequency : frequency,
        StereoPosition = CentrePosition,
        X = tileX * tileSize + tileSize / 2,
        Y = tileY * tileSize + tileSize / 2
    };

    public static SavedSound Serdes(SerdesName _, SavedSound x, ISerdes s)
    {
        ArgumentNullException.ThrowIfNull(s);
        x ??= new SavedSound();
        x.State = s.UInt8(nameof(State), x.State);
        x.Flags = s.UInt16(nameof(Flags), x.Flags);
        x.CurrentPriority = s.UInt16(nameof(CurrentPriority), x.CurrentPriority);
        x.SampleNumber = s.UInt16(nameof(SampleNumber), x.SampleNumber);
        x.CurrentVolume = s.UInt16(nameof(CurrentVolume), x.CurrentVolume);
        x.Frequency = s.UInt16(nameof(Frequency), x.Frequency);
        x.StereoPosition = s.UInt16(nameof(StereoPosition), x.StereoPosition);
        x.Handle = s.UInt32(nameof(Handle), x.Handle);
        x.Length = s.UInt32(nameof(Length), x.Length);
        x.Priority = s.UInt16(nameof(Priority), x.Priority);
        x.Volume = s.UInt16(nameof(Volume), x.Volume);
        x.Probability = s.UInt16(nameof(Probability), x.Probability);
        x.X = s.Int32(nameof(X), x.X);
        x.Y = s.Int32(nameof(Y), x.Y);
        return x;
    }
}
