using UAlbion.Formats.Config;
using UAlbion.Game.Events;

namespace UAlbion.Game.Gui.Controls;

/// <summary>
/// A question with several answers, or none. As long as it is there the keys belong to it: otherwise they would belong to the map behind
/// it, or to the fight, and Escape would open the main menu there.
/// </summary>
public abstract class QuestionDialog : ModalDialog
{
    protected QuestionDialog(DialogPositioning position, int depth) : base(position, depth) { }

    protected override void Subscribed()
    {
        base.Subscribed();
        Raise(new PushInputModeEvent(InputMode.Question));
    }

    protected override void Unsubscribed()
    {
        base.Unsubscribed();
        Raise(new PopInputModeEvent());
    }
}
