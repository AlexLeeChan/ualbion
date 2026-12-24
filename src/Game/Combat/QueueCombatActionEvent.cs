using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat;

/// <summary>
/// An order for the next round. It replaces the one the member has now, and stays for the following rounds as long as
/// it makes sense. An order that isn't possible is refused.
/// </summary>
/// <param name="Actor">The member of the party</param>
/// <param name="Action">What to do. With a long-range weapon in the hand an attack is always a shot.</param>
/// <param name="TargetTile">The square, 0..29. With -1 it is the first one that is possible.</param>
/// <param name="Spell">The spell to cast for <see cref="CombatAction.CastSpell"/>.</param>
/// <param name="Destination">Where a spell teleports somebody to, with -1 it is the first square that is possible.</param>
/// <param name="Item">The magic item to use for <see cref="CombatAction.UseItem"/>.</param>
[Event("queue_combat_action")]
public record QueueCombatActionEvent(
    [property: EventPart("actor")] SheetId Actor,
    [property: EventPart("action")] CombatAction Action,
    [property: EventPart("target", true, -1)] int TargetTile,
    [property: EventPart("spell", true)] SpellId Spell = default,
    [property: EventPart("item", true)] ItemId Item = default,
    [property: EventPart("destination", true, -1)] int Destination = -1) : EventRecord;
