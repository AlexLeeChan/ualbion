using System;
using System.Numerics;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Config;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

public class TextPromptDialog : ModalDialog
{
    const int Width = 162;
    const int CursorWidth = 5;
    readonly DynamicText _textSource;
    readonly TextBlock _block;
    readonly UiRectangle _cursor;

    public TextPromptDialog(int depth, IText title = null, string value = "") : base(DialogPositioning.Center, depth)
    {
        On<TextEntryCompleteEvent>(_ => Close());
        On<CloseWindowEvent>(_ => { Value = null; Close(); });
        On<TextEntryAbortEvent>(_ => { Value = null; Close(); });
        On<UiRightClickEvent>(e => { Value = null; Close(); e.Propagating = false; });
        On<IdleClockEvent>(IdleTick);
        On<TextEntryCharEvent>(e => Value += e.Character);
        On<TextEntryBackspaceEvent>(_ =>
        {
            if (Value.Length > 0)
                Value = Value[..^1];
        });

        // outer frame dims = 183x34
        // TextBox: 162x13 (incl. border)
        // Cursor: 5x8, white, period ~280ms

        _block = new TextBlock(value ?? "");
        _textSource = new DynamicText(() => [new TextBlock(GetVisiblePart()) { ArrangementFlags = TextArrangementFlags.NoWrap }]);
        _cursor = new UiRectangle(CommonColor.Transparent)
        {
            DrawSize = new Vector2(CursorWidth, 8),
            MeasureSize = new Vector2(CursorWidth, 8),
        };

        IUiElement stack = new FixedSize(Width, 13,
            new ButtonFrame(
                new HorizontalStacker(
                    new NonGreedy(new UiText(_textSource)),
                    _cursor,
                    new Spacing(0,0)))
            {
                State = ButtonState.Pressed
            });

        if (title != null)
            stack = new VerticalStacker(new Spacing(0, 3), new UiText(title), new Spacing(0, 3), new HorizontalStacker(new Spacing(3, 0), stack, new Spacing(3, 0)), new Spacing(0, 3));

        AttachChild(new DialogFrame(stack) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }

    // One line, always with its end. What is too long goes out of sight at the beginning
    string GetVisiblePart()
    {
        const int room = Width - 4 - CursorWidth; // Without the frame
        var texts = TryResolve<ITextManager>();
        var text = Value ?? "";
        while (texts != null && text.Length > 0 && texts.Measure(new TextBlock(text)).X > room)
            text = text[1..];
        return text;
    }

    void IdleTick(IdleClockEvent obj)
    {
        bool set = _cursor.Color == CommonColor.White;
        _cursor.Color = set ? CommonColor.Transparent : CommonColor.White;
    }

    protected override void Subscribed()
    {
        Raise(new PushInputModeEvent(InputMode.TextEntry));
    }

    protected override void Unsubscribed()
    {
        Raise(new PopInputModeEvent());
    }

    void Close()
    {
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler<EventArgs> Closed;
    public string Value
    {
        get => _block.Text;
        private set
        {
            _block.Text = value;
            _textSource.Invalidate();
        }
    }
}