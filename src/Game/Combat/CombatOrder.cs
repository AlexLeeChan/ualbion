using System.Collections.Generic;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat;

/// <summary>
/// What somebody is going to do in the next round. It is aimed at squares, not at people: whoever is there when it is
/// carried out gets hit.
/// </summary>
/// <param name="Action">The kind of action</param>
/// <param name="Path">The squares it is about. For a move all squares on the way, otherwise only the target.</param>
/// <param name="Spell">The spell to cast, or the one of the item</param>
/// <param name="Item">The item to use</param>
public sealed record CombatOrder(CombatAction Action, IReadOnlyList<int> Path, SpellId Spell = default, ItemId Item = default)
{
    /// <summary>Which one of several things of a kind. They can have different charges</summary>
    public ItemSlotId? Slot { get; init; }

    /// <summary>Where somebody is teleported to, -1 for everything else</summary>
    public int Destination { get; init; } = -1;

    public static CombatOrder None { get; } = new(CombatAction.None, []);
    public CombatOrder(CombatAction action, int target, SpellId spell = default, ItemId item = default) : this(action, [target], spell, item) { }

    /// <summary>The square where a move ends, or the one that is attacked. -1 if there is none.</summary>
    public int Target => Path.Count == 0 ? -1 : Path[^1];
}
