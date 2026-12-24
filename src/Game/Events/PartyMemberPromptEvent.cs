using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

public class PartyMemberPromptEvent : GameEvent, IQueryEvent<PartyMemberId>
{
    public StringId Prompt { get; }
    public PartyMemberId[] Members { get; }
    /// <summary>These are shown, but they can't be chosen. The text says why.</summary>
    public IReadOnlyDictionary<PartyMemberId, TextId> Refusals { get; init; }
    public bool IsMandatory { get; init; } // The player has to pick someone

    public PartyMemberPromptEvent(TextId prompt, PartyMemberId[] members = null) : this(new StringId(prompt), members) { }
    public PartyMemberPromptEvent(StringId prompt, PartyMemberId[] members = null)
    {
        Prompt = prompt;
        Members = members;
    }
}