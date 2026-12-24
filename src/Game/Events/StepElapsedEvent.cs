using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>Another 75 seconds of the game are over. Daily plans have an entry for each of these steps.</summary>
[Event("step_elapsed")]
public class StepElapsedEvent : GameEvent, IVerboseEvent
{
    public static StepElapsedEvent Instance { get; } = new();
}
