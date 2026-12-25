using System;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

public class NumericPromptDialog : QuestionDialog
{
    readonly int _min;
    readonly int _max;
    readonly bool _isMandatory;

    public NumericPromptDialog(IText text, int min, int max, int depth, int? start = null, bool isMandatory = false) : base(DialogPositioning.Center, depth)
    {
        On<CloseWindowEvent>(_ => Close());
        (_min, _max, _isMandatory) = (min, max, isMandatory);
        var textSection = new UiText(text);
        var slider = new Slider(() => Value, x => Value = x, min, max);
        var button = new Button(Base.SystemText.MsgBox_OK).OnClick(Close);
        Value = Math.Clamp(start ?? min, min, max);

        // 30
        var stack = new VerticalStacker(
            new ButtonFrame(
                new HorizontalStacker(
                    textSection,
                    new Spacing(0, 31)))
            {
                State = ButtonState.Pressed
            },
            new Spacing(0, 5),
            slider,
            new Spacing(0, 5),
            button,
            new Spacing(186, 0));
        AttachChild(new DialogFrame(stack) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }

    protected override void Respond(int number) => Value = Math.Clamp(number, _min, _max);
    protected override void Cancel()
    {
        if (_isMandatory)
            return;

        Value = Math.Clamp(0, _min, _max);
        Close();
    }

    void Close()
    {
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler<EventArgs> Closed;
    public int Value { get; private set; }
}