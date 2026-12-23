namespace UAlbion.Game.Events;

/// <summary>
/// Another game is about to begin, new or loaded. Everything that belongs to the current one has to go now: fights,
/// windows, event chains and the scenes to return to. Raised before anything of the next game exists.
///
/// Parts of scenes that aren't active don't receive events. They have to compare <see cref="State.IGameState.Session"/>
/// when they become active again.
/// </summary>
public class SessionEndingEvent : GameEvent;
