using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>A saved game has been written, with everything that belongs to it</summary>
[Event("game_saved")]
public class GameSavedEvent : GameEvent;
