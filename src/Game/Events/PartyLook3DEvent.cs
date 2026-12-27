using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("party_look_3d", "Look further up (1) or down (-1)")]
public class PartyLook3DEvent(int steps) : Event, IVerboseEvent
{
    [EventPart("steps")] public int Steps { get; } = steps;
}
