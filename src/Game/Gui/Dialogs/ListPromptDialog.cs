using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>
/// Lets the player choose from a list. What can't be chosen is red, and says why when it's clicked. Long lists are
/// scrolled with the mouse wheel or the buttons beside them.
/// </summary>
public class ListPromptDialog : QuestionDialog
{
    const int Width = 120;
    const int RowHeight = 13;
    const int MaxRows = 10;
    const int ScrollBarWidth = 6;

    readonly IReadOnlyList<ListPromptOption> _options;
    readonly ITextFormatter _tf;
    int _first;
    int _version = 1;

    public event EventHandler Closed;
    public int Result { get; private set; } = -1;

    public ListPromptDialog(ITextFormatter tf, int depth, StringId prompt, IReadOnlyList<ListPromptOption> options)
        : base(DialogPositioning.Center, depth)
    {
        _tf = tf;
        _options = options;

        OnDismiss(() => Close());
        On<CloseWindowEvent>(_ => Close());
        On<UiRightClickEvent>(e => { Close(); e.Propagating = false; });
        On<ScrollWindowEvent>(e => Scroll(e.Lines + e.Pages * MaxRows));
        On<UiScrollEvent>(e => Scroll(-Math.Sign(e.Delta)));

        int count = Math.Min(MaxRows, _options.Count);
        var rows = Enumerable.Range(0, count).Select(BuildRow).ToArray();
        IUiElement list = new FixedSize(Width, count * RowHeight, new VerticalStacker(rows));
        if (_options.Count > MaxRows)
        {
            list = new HorizontalStacker(
                list,
                new Spacing(2, 0),
                new VerticalStacker(
                    new Button("<") { Typematic = true }.OnClick(() => Scroll(-1)),
                    new FixedSize(ScrollBarWidth, count * RowHeight - 26, new ScrollBar(
                        CommonColor.BlueGrey4,
                        ScrollBarWidth,
                        () => (_first, _options.Count, MaxRows)) { Scroll = x => Scroll(x - _first) }),
                    new Button(">") { Typematic = true }.OnClick(() => Scroll(1))));
        }

        AttachChild(new DialogFrame(new Padding(new VerticalStacker(
            new GroupingFrame(list),
            new Spacing(0, 3),
            new GroupingFrame(new FixedSize(Width, 10, new UiTextBuilder(prompt).Center()))), 6)));
    }

    void Scroll(int rows)
    {
        _first = Math.Clamp(_first + rows, 0, Math.Max(0, _options.Count - MaxRows));
        _version++;
    }

    IUiElement BuildRow(int row)
    {
        var text = new DynamicText(() =>
        {
            var option = _options[_first + row];
            var blocks = option.Text.GetBlocks().ToArray();
            if (!option.Refusal.IsNone)
                foreach (var block in blocks)
                    block.InkId = Base.Ink.YellowOrange;
            return blocks;
        }, _ => _version);

        return new Button(new UiText(text)) { Theme = ButtonTheme.Frameless }.OnClick(() => Choose(_first + row));
    }

    void Choose(int index)
    {
        var refusal = _options[index].Refusal;
        if (!refusal.IsNone)
        {
            Raise(new HoverTextEvent(_tf.Format(refusal)));
            return;
        }

        Result = index;
        Close();
    }

    protected override void Cancel() => Close();
    protected override void Respond(int number)
    {
        if (number >= 1 && number <= _options.Count)
            Choose(number - 1);
    }

    void Close()
    {
        Raise(new HoverTextEvent(null)); // Reasons why something can't be chosen don't matter any more
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }
}
