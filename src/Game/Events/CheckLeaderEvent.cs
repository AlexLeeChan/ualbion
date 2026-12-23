namespace UAlbion.Game.Events;

/// <summary>
/// Raised during and after a fight, when anything may have happened to the leader. Completes when the party has
/// somebody who is fit to lead it, i.e. after the player has chosen.
/// </summary>
public class CheckLeaderEvent : GameEvent;
