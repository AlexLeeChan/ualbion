using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>Show a system text in a window and wait until the player closes it.</summary>
public class ShowMessageEvent : GameEvent
{
    public ShowMessageEvent(TextId textId) => TextId = textId;
    public TextId TextId { get; }
}
