using UAlbion.Api.Eventing;

namespace UAlbion.Core.Events;

[Event("e:fullscreen", "Fill the whole screen, or be a window. It is remembered")]
public class SetFullscreenEvent(bool isFullscreen) : EngineEvent
{
    [EventPart("on")] public bool IsFullscreen { get; } = isFullscreen;
}

/// <summary>For whoever shows which of the two it is</summary>
public class FullscreenChangedEvent(bool isFullscreen) : EngineEvent
{
    public bool IsFullscreen { get; } = isFullscreen;
}
