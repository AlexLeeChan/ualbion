using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("talk_to_3d", "Turn to somebody on a 3D map and talk to him")]
public class TalkTo3DEvent(byte npcNum) : GameEvent
{
    [EventPart("npcNum")] public byte NpcNum { get; } = npcNum;
}
