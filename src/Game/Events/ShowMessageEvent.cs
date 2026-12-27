using UAlbion.Formats.Ids;
using UAlbion.Game.Text;

namespace UAlbion.Game.Events;

/// <summary>Show a text in a window and wait until the player closes it.</summary>
public class ShowMessageEvent : GameEvent
{
    public ShowMessageEvent(TextId textId) => TextId = textId;
    public ShowMessageEvent(IText text) => Text = text;
    public TextId TextId { get; }
    public IText Text { get; } // Only if it isn't a system text
}
