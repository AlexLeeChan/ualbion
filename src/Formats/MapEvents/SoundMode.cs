using System.Diagnostics.CodeAnalysis;
namespace UAlbion.Formats.MapEvents;

/// <summary>What a sound event is about (Sound_event)</summary>
[SuppressMessage("", "CA1027")]
public enum SoundMode : byte
{
    MapMusic = 0, // The number is a kind of music, which the map keeps. 255 = that of the map
    GlobalOneShot = 1,
    AmbientSong = 2, // Has no effect in the original
    Jingle = 3, // A song that is played once, in addition to the others
    LocalLoop = 4 // A sound at a place of the map, number 0 makes the place silent
}
