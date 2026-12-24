using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("talk_to_2d", "Turn to somebody on a 2D map and talk to him")]
public class TalkTo2DEvent(byte npcNum) : GameEvent
{
    [EventPart("npcNum")] public byte NpcNum { get; } = npcNum;
}
