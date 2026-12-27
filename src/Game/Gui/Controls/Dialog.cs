using System;
using UAlbion.Game.Events;

namespace UAlbion.Game.Gui.Controls;

public interface IDialog : IUiElement
{
    int Depth { get; }
    DialogPositioning Positioning { get; }
}

public class Dialog : UiElement, IDialog
{
    protected Dialog(DialogPositioning position, int depth = 0)
    {
        On<CollectDialogsEvent>(e => e.Dialogs.Add(this));
        Positioning = position;
        Depth = depth;
    }

    /// <summary>
    /// For windows that belong to the whole program and not to a screen, i.e. those of the menus. Without this they would lie over whatever comes next, another
    /// screen or a film. The menu that has opened them comes back, and goes with its own screen at once.
    /// </summary>
    /// <param name="cancel">As if the player had done it</param>
    protected void DisappearWithScreen(Action cancel)
    {
        On<ScreenEndingEvent>(_ => cancel());
        On<PlayFilmEvent>(_ => cancel());
    }

    public int Depth { get; }
    public DialogPositioning Positioning { get; }
}