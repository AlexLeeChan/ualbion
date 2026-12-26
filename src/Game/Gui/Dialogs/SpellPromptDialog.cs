using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Magic;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>
/// The spells that somebody knows: name, how well he knows it, and how many times he can cast it. The status bar tells what
/// it costs, or why it isn't possible. Laid out like in the original, a long list has a bar to scroll.
/// </summary>
public class SpellPromptDialog : QuestionDialog
{
    const int RowWidth = 192;
    const int RowHeight = 13;
    const int MaxRows = 10;
    const int ScrollBarWidth = 8;

    readonly IReadOnlyList<SpellChoice> _choices;
    readonly ITextFormatter _tf;
    int _first;
    int _version = 1;

    public event EventHandler Closed;
    public int Result { get; private set; } = -1;

    public SpellPromptDialog(ITextFormatter tf, int depth, IReadOnlyList<SpellChoice> choices) : base(DialogPositioning.Center, depth)
    {
        _tf = tf;
        _choices = choices;

        OnDismiss(() => Close());
        On<CloseWindowEvent>(_ => Close());
        On<UiRightClickEvent>(e => { Close(); e.Propagating = false; });
        On<ScrollWindowEvent>(e => Scroll(e.Lines + e.Pages * MaxRows));
        On<UiScrollEvent>(e => Scroll(-Math.Sign(e.Delta)));

        int count = Math.Min(MaxRows, _choices.Count);
        IUiElement list = new GroupingFrame(new FixedSize(RowWidth, count * RowHeight, new VerticalStacker(Enumerable.Range(0, count).Select(BuildRow).ToArray())));
        if (_choices.Count > MaxRows)
        {
            list = new HorizontalStacker(
                list,
                new Spacing(3, 0),
                new VerticalStacker(
                    new Button("<") { Typematic = true }.OnClick(() => Scroll(-1)),
                    new FixedSize(ScrollBarWidth, count * RowHeight - 26, new ScrollBar(CommonColor.BlueGrey4, ScrollBarWidth, () => (_first, _choices.Count, MaxRows)) { Scroll = x => Scroll(x - _first) }),
                    new Button(">") { Typematic = true }.OnClick(() => Scroll(1))));
        }

        AttachChild(new DialogFrame(new Padding(list, 6)));
    }

    void Scroll(int rows)
    {
        _first = Math.Clamp(_first + rows, 0, Math.Max(0, _choices.Count - MaxRows));
        _version++;
        Raise(new HoverAgainEvent()); // Another spell lies under the pointer
    }

    IUiElement BuildRow(int row)
    {
        SpellChoice Choice() => _choices[_first + row];
        DynamicText Text(Func<SpellChoice, string> text, Func<SpellChoice, bool> isRefused, TextAlignment alignment) => new(() =>
        [
            new TextBlock(text(Choice())) { InkId = isRefused(Choice()) ? Base.Ink.YellowOrange : Base.Ink.White, Alignment = alignment, ArrangementFlags = TextArrangementFlags.NoWrap }
        ], _ => _version);

        var name = new UiText(Text(x => Assets.LoadStringSafe(x.Spell.Name), x => x.State == SpellState.WrongPlace, TextAlignment.Left));
        var number = new UiText(Text(
            x => x.Count == null ? "" : Math.Min(x.Count.Value, 999).ToString(CultureInfo.InvariantCulture),
            x => x.State != SpellState.Possible,
            TextAlignment.Center));

        var content = new FixedPositionStacker()
            .Add(new Spacing(RowWidth - 2, RowHeight - 2), 0, 0) // A button is always two larger
            .Add(name, 2, 1, 118, 10)
            .Add(new SpellStrengthBar(() => Choice().Strength), 121, 3, SpellStrengthBar.Width, SpellStrengthBar.Height)
            .Add(number, 174, 1, 16, 10);

        return new Button(content) { Theme = ButtonTheme.Frameless, Padding = 0, Margin = 0 }
            .OnClick(() => Choose(_first + row))
            .OnHover(() => Raise(new HoverTextEvent(Describe(Choice()))))
            .OnBlur(() => Raise(new HoverTextEvent(null)));
    }

    IText Describe(SpellChoice choice) => choice.State == SpellState.CostsLife
        ? _tf.Format(Base.SystemText.SpellSelect_NeedsNSPAndNLP, choice.Spell.Cost, choice.PriceInLife)
        : _tf.Format(Base.SystemText.SpellSelect_NeedsNSpellPoints, choice.Spell.Cost);

    void Choose(int index)
    {
        switch (_choices[index].State)
        {
            case SpellState.WrongPlace: Raise(new HoverTextEvent(_tf.Format(Base.SystemText.SpellSelect_CannotBeCastHereAndNow))); break;
            case SpellState.TooExpensive: Raise(new HoverTextEvent(_tf.Format(Base.SystemText.SpellSelect_NotStrongEnoughToCastThisSpell))); break;
            default:
                Result = index;
                Close();
                break;
        }
    }

    protected override void Cancel() => Close();
    protected override void Respond(int number)
    {
        if (number >= 1 && number <= _choices.Count)
            Choose(number - 1);
    }

    void Close()
    {
        Raise(new HoverTextEvent(null)); // Reasons why something can't be chosen don't matter any more
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>How well somebody knows a spell: a hollow bar with a gleam on it, filled from dark green to yellow</summary>
public class SpellStrengthBar : UiElement
{
    public const int Width = 52;
    public const int Height = 6;
    const int Length = Width - 2;
    static readonly (CommonColor Colour, int Length)[] Colours =
    [
        (CommonColor.Green2, 6), (CommonColor.Green3, 9), (CommonColor.Green4, 8),
        (CommonColor.Green5, 9), (CommonColor.Green6, 8), (CommonColor.Yellow4, 10)
    ];

    static readonly (CommonColor Colour, int X, int Length)[] Gleams =
    [
        (CommonColor.BlueGrey3, 3, 5), (CommonColor.White, 5, 2), (CommonColor.BlueGrey3, 13, 5), (CommonColor.BlueGrey5, 14, 3),
        (CommonColor.BlueGrey3, 29, 6), (CommonColor.White, 31, 2), (CommonColor.BlueGrey2, 40, 7), (CommonColor.BlueGrey5, 42, 2)
    ];

    readonly Func<int> _getPercent;
    readonly List<(UiRectangle Element, Rectangle Place)> _fixed = [];
    readonly List<UiRectangle> _parts = [];

    public SpellStrengthBar(Func<int> getPercent)
    {
        _getPercent = getPercent;
        void Add(CommonColor colour, int x, int y, int width, int height) => _fixed.Add((AttachChild(new UiRectangle(colour)), new Rectangle(x, y, width, height)));

        Add(CommonColor.Black2, 0, 0, Width, Height);
        Add(CommonColor.Grey8, 1, Height - 1, Width - 1, 1);
        Add(CommonColor.Grey8, Width - 1, 1, 1, Height - 1);
        Add(CommonColor.Grey4, 1, 1, Length, Height - 2);
        foreach (var x in Gleams)
            Add(x.Colour, 1 + x.X, 1, x.Length, 1);
        foreach (var x in Colours)
            _parts.Add(AttachChild(new UiRectangle(x.Colour)));
    }

    public override Vector2 GetSize() => new(Width, Height);

    protected override int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);
        int layer = order;
        void Put(UiRectangle x, int left, int top, int width, int height)
        {
            x.MeasureSize = x.DrawSize = new Vector2(width, height);
            func(x, new Rectangle(extents.X + left, extents.Y + top, width, height), ++layer, context);
        }

        const int hollow = 4; // The gleam is in front of the colours
        foreach (var (element, place) in _fixed.Take(hollow))
            Put(element, place.X, place.Y, place.Width, place.Height);

        int left = 0, length = Math.Clamp(_getPercent() / 2, 0, Length);
        for (int i = 0; i < _parts.Count; i++)
        {
            Put(_parts[i], 1 + left, 1, Math.Clamp(length - left, 0, Colours[i].Length), Height - 2);
            left += Colours[i].Length;
        }

        foreach (var (element, place) in _fixed.Skip(hollow))
            Put(element, place.X, place.Y, place.Width, place.Height);
        return layer;
    }

    // Something to look at, not to click on
    public override int Selection(Rectangle extents, int order, SelectionContext context) => order;
}
