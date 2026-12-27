using UAlbion.Game.Gui.Dialogs;

namespace UAlbion.Game.Gui.Text;

public interface IConversationManager
{
    Conversation Conversation { get; }

    /// <summary>Is there a text of a script in the active scene, outside of a conversation?</summary>
    bool HasText { get; }
}