using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Text;

namespace UAlbion.Game.Events;

[Event("prompt:yes_no")]
public class YesNoPromptEvent : Event, IQueryEvent<bool>, IVerboseEvent
{
    public YesNoPromptEvent(TextId textId) => StringId = new StringId(textId);

    [EventConstructor]
    public YesNoPromptEvent(StringId stringId) => StringId = stringId;
    [EventPart("id")] public StringId StringId { get; }
    public IText Text { get; init; } // If there is something to fill in, e.g. a price

    /// <summary>The player has to choose. So it is with all questions of the story: "no" can be an answer for good there, or no "no" at all</summary>
    public bool IsMandatory { get; init; }
}