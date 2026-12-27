using UAlbion.Api.Eventing;

namespace UAlbion.Formats.ScriptEvents;

[Event("play")] // USED IN SCRIPT
public class PlayEvent : Event
{
    public PlayEvent(int frames) { Frames = frames; }
    [EventPart("frames")] public int Frames { get; }
}