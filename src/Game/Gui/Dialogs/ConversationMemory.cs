using System;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

static class ConversationMemory
{
    /// <summary>The entry that stands for an action towards someone, in the form used by saved games.</summary>
    public static VisitedEvent GetEntry(SheetId partner, EventAction action, IWordLookup words)
    {
        ArgumentNullException.ThrowIfNull(action);
        int value = action.Type switch
        {
            ActionType.Word => words?.GetMergedIndex(new WordId(action.Argument.Type, action.Argument.Id)) ?? 0xffff,
            ActionType.AskAboutItem => action.Argument.Id,
            ActionType.DialogueLine => action.Argument.Id * 256 + action.Block,
            _ => 0
        };

        return new VisitedEvent(partner, action.Type, (ushort)value);
    }
}
