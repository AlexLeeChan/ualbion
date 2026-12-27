using UAlbion.Formats.Config;
using UAlbion.Game.Events;

namespace UAlbion.Game.Gui.Controls;

/// <summary>
/// A question with several answers, or none. As long as it is there the keys belong to it: otherwise they would belong to the map behind
/// it, or to the fight, and Escape would open the main menu there. With several of them they belong to the one on top.
/// </summary>
/// <remarks>
/// The original knows no keys in its questions. The right button closes those that somebody chooses from, a person, a spell, a thing or a list, but
/// does nothing where there are buttons for the answer, "yes" and "no" or "OK". Both are the same here.
/// </remarks>
public abstract class QuestionDialog : ModalDialog
{
    protected QuestionDialog(DialogPositioning position, int depth) : base(position, depth)
    {
        On<CancelQuestionEvent>(_ => { if (IsOnTop) Cancel(); });
        On<RespondEvent>(e => { if (IsOnTop) Respond(e.Option); });
        On<ConfirmQuestionEvent>(_ => { if (IsOnTop) Confirm(); });
        On<DeleteDigitEvent>(_ => { if (IsOnTop) DeleteDigit(); });
    }

    bool IsOnTop => TryResolve<IDialogManager>()?.IsOnTop(this) != false;

    /// <summary>Escape: "no", or nothing of what is offered. Where the player has to choose it does nothing</summary>
    protected abstract void Cancel();

    /// <summary>The digits, also those of the number pad</summary>
    /// <param name="number">From 1 on for the answers there are, 0 is only of use for numbers</param>
    protected abstract void Respond(int number);

    /// <summary>Enter, where there is an "OK"</summary>
    protected virtual void Confirm() { }

    /// <summary>Backspace, where one types a number</summary>
    protected virtual void DeleteDigit() { }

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
