using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("monsters_pause", "The party has fled. For a while the monsters on this map leave it alone")]
public class MonstersPauseEvent : GameEvent;
