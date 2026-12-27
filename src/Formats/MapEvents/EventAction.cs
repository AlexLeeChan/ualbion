using System;
using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;

namespace UAlbion.Formats.MapEvents;

/// <summary>How the owner of an event set stands to whoever performs an action.</summary>
public enum ActionRelation
{
    Self = 0,
    Friend = 1,
    Enemy = 2,
}

public enum ActionActor
{
    None, // Nobody in particular, e.g. a signal sent by a map
    PartyMember,
    Partner, // The NPC the party is talking to
    Monster,
}

/// <summary>
/// Something that the scripts can react to: a question in a conversation, moving an item, casting a
/// spell, making camp or a signal from a map.
///
/// The event sets that might be interested are asked one after the other. A chain that starts with a
/// matching action event is run, and can use the execute event to forbid the deed itself or to have it
/// done right away. When nobody objected, the deed is done at the very end.
/// </summary>
public class EventAction
{
    public const byte AnyBlock = 255; // An action event with this block accepts every block
    public const int AnyValue = 32000; // Same for the argument

    public EventAction(ActionType type, byte block = 0, AssetId argument = default)
    {
        Type = type;
        Block = block;
        Argument = argument;
    }

    public ActionType Type { get; }
    public byte Block { get; } // Item type, spell number, chosen answer etc
    public AssetId Argument { get; } // Word, item, spell class etc. Only the number is compared
    public ActionActor Actor { get; init; }
    public PartyMemberId ActorId { get; init; } // Only when Actor is PartyMember
    public bool InCombat { get; init; } // The partner of a conversation isn't asked during a fight

    /// <summary>The deed itself. Returns true if it succeeded. Null if the action is only a message to the scripts.</summary>
    public Func<AlbionTask<bool>> Deed { get; init; }

    /// <summary>When set the deed won't be done unless a chain explicitly allows it (e.g. giving an item away).</summary>
    public bool IsForbidden { get; set; }
    public bool IsDone { get; set; } // Every interested party was asked, and the deed was done if there was one
    public bool IsSuccessful { get; set; }
    public bool FoundChain { get; set; }
    public bool PartnerReacted { get; set; }

    public static EventAction ForSpell(ActionType type, SpellData spell, PartyMemberId caster, Func<AlbionTask<bool>> deed)
    {
        ArgumentNullException.ThrowIfNull(spell);
        return new EventAction(type, (byte)(spell.OffsetInClass + 1), new AssetId(AssetType.Unknown, (int)spell.Class))
        {
            Actor = ActionActor.PartyMember,
            ActorId = caster,
            InCombat = type == ActionType.CombatSpell,
            Deed = deed
        };
    }

    public override string ToString() => $"{Type} {Block} {Argument} by {Actor} {ActorId}";

    /// <summary>
    /// Find the chain that fits the action best: an exact match wins at once, otherwise the last of the chains
    /// that match with one wildcard, otherwise the last one with two wildcards.
    /// </summary>
    /// <param name="events">The events of the set or map</param>
    /// <param name="chains">The first events of the chains to consider</param>
    /// <param name="relation">Who is acting from the point of view of the set's owner, null if that doesn't matter.</param>
    /// <returns>The index of the first event of the chain</returns>
    public ushort? FindChain(IList<EventNode> events, IEnumerable<ushort> chains, ActionRelation? relation)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(chains);

        ushort? result = null;
        bool isVague = true; // True while the only match so far accepts any block and any argument
        foreach (var index in chains)
        {
            if (index >= events.Count || events[index].Event is not ActionEvent e) // 0xffff = unused chain
                continue;

            if (e.ActionType != Type)
                continue;

            if (relation.HasValue && (e.Unk2 & (1 << (int)relation.Value)) == 0)
                continue;

            bool sameBlock = e.Block == Block;
            bool sameValue = e.Argument.Id == Argument.Id;
            if (sameBlock && sameValue)
                return index;

            if (!sameBlock && e.Block != AnyBlock || !sameValue && e.Argument.Id != AnyValue)
                continue;

            bool vague = !sameBlock && !sameValue;
            if (vague && !isVague)
                continue;

            result = index;
            isVague = vague;
        }

        return result;
    }

    public ushort? FindChain(IEventSet set, ActionRelation? relation)
        => set?.Chains == null ? null : FindChain(set.Events, set.Chains, relation);
}
