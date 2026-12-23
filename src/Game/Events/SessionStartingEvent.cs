namespace UAlbion.Game.Events;

/// <summary>
/// A new game or a saved one is about to begin: its data is there, but the map isn't. Whatever still waits for an
/// answer that belongs to the previous game has to go away now.
/// </summary>
public class SessionStartingEvent : GameEvent;
