using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

[Event("prompt:text")]
public class TextPromptEvent : Event, IQueryEvent<string>
{
    /// <summary>What is written above the line, may be none</summary>
    public TextId Title { get; init; }

    /// <summary>What stands in the line at first</summary>
    public string Value { get; init; } = "";
}