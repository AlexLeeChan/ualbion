using System;
using System.Numerics;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>"How many?", for everything: things, money, hours, points. Size and places are those of the original</summary>
public class NumericPromptDialog : QuestionDialog
{
    const int Width = 200 - 2 * DialogFrame.FrameOffsetX;
    const int Height = 92 - 2 * DialogFrame.FrameOffsetY;
    const int Left = 6;
    const int TextTop = 5;
    const int TextHeight = 32; // Three lines
    const int TextBoxEdge = 2;

    readonly int _min;
    readonly int _max;
    readonly bool _isMandatory;
    int? _typed; // What the digits have given so far. It can be less than what is allowed, e.g. the first 1 of 12 when it has to be 10 at least

    public NumericPromptDialog(
        IText text, int min, int max, int depth, int? start = null, bool isMandatory = false,
        UiElement picture = null, Vector2 pictureSize = default, Func<int, string> format = null) : base(DialogPositioning.Center, depth)
    {
        On<CloseWindowEvent>(_ => Close());
        On<ScrollWindowEvent>(e => // As the small buttons, up is more. A page is ten
        {
            _typed = null;
            Value = e.IsToTheEnd ? e.Pages < 0 ? _max : _min : (int)Math.Clamp(Value - e.Lines - 10L * e.Pages, _min, _max);
        });
        (_min, _max, _isMandatory) = (min, max, isMandatory);
        Value = Math.Clamp(start ?? min, min, max);

        var content = new FixedPositionStacker();
        int left = Left;
        if (picture != null)
        {
            var (w, h) = ((int)pictureSize.X, (int)pictureSize.Y);
            content.Add(new GroupingFrame(picture) { Padding = 0 }, left, TextTop + (TextHeight - 2 - w) / 2, w + 2, h + 2); // All of them are as wide as they are high, more or less
            left += w + 4;
        }

        int width = GetTextWidth((int)pictureSize.X);
        content.Add(new GroupingFrame(new UiText(text, width).Scrollable()), left, TextTop, width + 2 * TextBoxEdge, TextHeight);
        content.Add(new Slider(() => Value, x => { Value = x; _typed = null; }, min, max, format), 40, 42, 106, 14);
        content.Add(new Button(Base.SystemText.MsgBox_OK) { DoubleFrame = true, Margin = 0 }.OnClick(Close), 67, 60, 52, 13);
        content.Add(new Spacing(Width, Height), 0, 0);
        AttachChild(new DialogFrame(content) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }

    public static int GetTextWidth(int pictureWidth) => Width - 2 * Left - 1 - 2 * TextBoxEdge - (pictureWidth == 0 ? 0 : pictureWidth + 4);

    /// <summary>One digit after the other, as one writes a number. The first one replaces what the window began with. The original only knows the slider</summary>
    protected override void Respond(int number)
    {
        if (number is >= 0 and <= 9)
            Type((int)Math.Min((_typed ?? 0) * 10L + number, _max));
        else // No key gives that. Scripts and tests answer with the whole number
            Type(Math.Clamp(number, _min, _max));
    }

    protected override void DeleteDigit() => Type((_typed ?? Value) / 10);
    protected override void Confirm() => Close();

    void Type(int number)
    {
        _typed = number;
        Value = Math.Clamp(number, _min, _max);
    }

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
