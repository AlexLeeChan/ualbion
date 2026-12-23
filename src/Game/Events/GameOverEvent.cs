using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>The whole party is down. There is nothing left to do but to load a saved game.</summary>
[Event("game_over", "End the current game")]
public class GameOverEvent : GameEvent;
