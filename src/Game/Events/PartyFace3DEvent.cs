using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("party_face_3d", "Turn towards a place on a 3D map")]
public class PartyFace3DEvent(float x, float y) : GameEvent, IVerboseEvent
{
    [EventPart("x")] public float X { get; } = x;
    [EventPart("y")] public float Y { get; } = y;
}
