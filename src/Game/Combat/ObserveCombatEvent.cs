using UAlbion.Api.Eventing;

namespace UAlbion.Game.Combat;

[Event("observe_combat", "Hide the combat grid until the next click, to see the monsters")]
public record ObserveCombatEvent : EventRecord;
