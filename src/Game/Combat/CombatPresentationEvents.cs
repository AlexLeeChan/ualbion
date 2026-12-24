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

/// <summary>Somebody on a square was hurt or healed. Raised before he disappears if it killed him.</summary>
public record CombatHitEvent(int TileIndex, int Amount, bool Killed, bool Heal, SheetId Victim = default) : EventRecord, IVerboseEvent;

/// <summary>A spell was cast. CombatAudio maps it to its sequence of samples.</summary>
public record CombatCastEvent(SpellId SpellId) : EventRecord, IVerboseEvent;

/// <summary>
/// The visual side of a spell — the school-intro orb, the caster→target projectile flight and the on-target impact
/// burst/flash (see docs/re/RE_SPELLANIM.md / CombatSpellFx). TargetTiles are the squares of everybody it hits.
/// </summary>
public record CombatSpellCastEvent(SpellId SpellId, int CasterTile, IReadOnlyList<int> TargetTiles) : EventRecord, IVerboseEvent;

/// <summary>
/// The occupant of TileIndex was banished (a Banish-demon spell killed it) — the battle view plays the soul-rise
/// dissolve (RE 6 worker 0xa1b20) instead of the normal Die-and-freeze. Raised before the kill's CombatHitEvent.
/// </summary>
public record CombatSoulRiseEvent(int TileIndex) : EventRecord, IVerboseEvent;

/// <summary>Somebody walks, square by square. He is already at the end of the way.</summary>
public record CombatWalkEvent(int FromTile, IReadOnlyList<int> Waypoints) : EventRecord, IVerboseEvent;

/// <summary>The squares that somebody's order is about, 0 when the pointer has left him</summary>
public record CombatTargetHighlightEvent(uint Squares) : EventRecord, IVerboseEvent;

/// <summary>The squares that can be chosen for an order (one bit for each), and those that somebody else has already taken.</summary>
public record CombatSquaresEvent(uint Allowed, uint Refused) : EventRecord, IVerboseEvent;
