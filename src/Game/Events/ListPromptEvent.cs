using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Text;

namespace UAlbion.Game.Events;

/// <summary>Let the player choose from a list. The result is the index, or -1 if he doesn't want any of it.</summary>
public class ListPromptEvent(TextId prompt, IReadOnlyList<ListPromptOption> options) : GameEvent, IQueryEvent<int>
{
    public StringId Prompt { get; } = new(prompt);
    public IReadOnlyList<ListPromptOption> Options { get; } = options;
}

public record ListPromptOption(IText Text)
{
    public TextId Refusal { get; init; } = TextId.None; // Why it can't be chosen
}
