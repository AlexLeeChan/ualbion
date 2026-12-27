using UAlbion.Api.Eventing;

namespace UAlbion.Core.Events;

/// <summary>
/// What lies under the pointer has changed, while the pointer stands still: whatever is shown because of it is shown anew, as if the pointer had only just come there.
/// Nobody is told that it has left, so a button stays pressed
/// </summary>
[Event("hover_again")] public class HoverAgainEvent : Event, IVerboseEvent { }

/// <summary>Everything under the pointer is about to be told again. What it has shown before has to go first</summary>
public class HoverRefreshEvent : Event, IVerboseEvent
{
    /// <summary>There is something to read that has nothing to do with the pointer. It mustn't be overwritten</summary>
    public bool IsRefused { get; set; }
}

/// <summary>Something that the pointer was over is gone. It can't take back any more what it has shown, so whoever shows it has to do so</summary>
public class HoverLostEvent : Event, IVerboseEvent { }
