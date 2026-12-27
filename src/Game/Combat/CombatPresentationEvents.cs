using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat;

// What there is to see and hear in a battle. The battle itself has already changed when one of these is raised, and
// waits until the view has played it.

/// <summary>A monster plays one of its animations</summary>
public record CombatAnimationEvent(int TileIndex, CombatAnimationId Animation) : EventRecord, IVerboseEvent;

/// <summary>A member of the party strikes at a square</summary>
public record CombatBlowEvent(int TileIndex) : EventRecord, IVerboseEvent;

/// <summary>Something flies from one square to another. See <see cref="CombatProjectile"/> for the kinds.</summary>
public record CombatShotEvent(int FromTile, int ToTile, int Kind) : EventRecord, IVerboseEvent;

/// <summary>The one who was on this square has run away</summary>
public record CombatFleeEvent(int TileIndex) : EventRecord, IVerboseEvent;

/// <summary>Somebody on a square was hurt. Raised before he disappears if it killed him.</summary>
public record CombatHitEvent(int TileIndex, int Amount, bool Killed, SheetId Victim = default) : EventRecord, IVerboseEvent;

/// <summary>A spell has left nothing of the one who was on this square, not even a corpse.</summary>
public record CombatDestroyedEvent(int TileIndex) : EventRecord, IVerboseEvent;

/// <summary>Somebody is at another square, without having walked there.</summary>
public record CombatBlinkEvent(int FromTile, int ToTile) : EventRecord, IVerboseEvent;

/// <summary>Somebody walks, square by square. He is already at the end of the way.</summary>
public record CombatWalkEvent(int FromTile, IReadOnlyList<int> Waypoints) : EventRecord, IVerboseEvent;

/// <summary>The squares that somebody's order is about, 0 when the pointer has left him</summary>
public record CombatTargetHighlightEvent(uint Squares) : EventRecord, IVerboseEvent;

/// <summary>The squares that can be chosen for an order (one bit for each), and those that somebody else has already taken.</summary>
public record CombatSquaresEvent(uint Allowed, uint Refused, bool AreRows = false) : EventRecord, IVerboseEvent;
