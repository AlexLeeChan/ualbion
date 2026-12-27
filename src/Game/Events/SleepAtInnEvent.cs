using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>A night in a proper bed. The better the inn, the more of their points come back. Nobody needs rations.</summary>
[Event("sleep_at_inn")]
public class SleepAtInnEvent(int percent) : GameEvent
{
    [EventPart("percent")] public int Percent { get; } = percent;
}
