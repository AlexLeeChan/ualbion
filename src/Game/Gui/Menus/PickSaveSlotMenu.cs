using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Input;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Menus;

/// <summary>
/// The saved games, the newest one first. When somebody saves, the first row is a new one. The keys and the mouse choose the same row: Enter takes it, and it is the
/// first one as long as nobody has moved. A mouse that only happens to lie there doesn't count
/// </summary>
public class PickSaveSlotMenu : QuestionDialog
{
    const int RowsPerPage = 10;
    const int MaxSaveSlotWidth = 280;
    const int GapBeforeTime = 8;

    readonly bool _isSaving;
    readonly StringId _stringId;
    readonly SavedGameList _list = new(RowsPerPage);
    readonly Dictionary<int, Button> _buttons = []; // By the number of the row
    Vector2? _pointer; // Where the mouse has been seen last
    int? _pointedRow;

    public PickSaveSlotMenu(bool isSaving, TextId textId, int depth) : this(isSaving, new StringId(textId), depth) { }
    public PickSaveSlotMenu(bool isSaving, StringId stringId, int depth) : base(DialogPositioning.Center, depth)
    {
        DisappearWithScreen(Cancel);
        On<UiRightClickEvent>(e =>
        {
            Cancel();
            e.Propagating = false;
        });
        On<CloseWindowEvent>(e =>
        {
            Cancel();
            e.Propagating = false;
        });
        On<ScrollWindowEvent>(e => Move(() => _list.Move(e.Lines, e.Pages)));
        On<UiScrollEvent>(e => Move(() => _list.TurnPage(-Math.Sign(e.Delta))));
        On<EngineUpdateEvent>(_ => FollowPointer());
        On<GameSavedEvent>(_ => Load()); // Also with the keys, or by the program itself

        _isSaving = isSaving;
        _stringId = stringId;
    }

    public event EventHandler<ushort?> Closed;

    protected override void Cancel() => Close(null);
    protected override void Respond(int number) { } // Is it the row or the place? Better none of them
    protected override void Confirm()
    {
        if (_list.Chosen < _list.Rows.Count)
            Close(_list.Rows[_list.Chosen].Place);
    }

    void Close(ushort? place)
    {
        Remove(); // First, so that the keys of the next screen come on top
        Closed?.Invoke(this, place);
    }

    protected override void Subscribed()
    {
        base.Subscribed();
        _pointer = TryResolve<ICursorManager>()?.Position;
        Load();
    }

    void Load()
    {
        SavedGameInfo.MendAll(Resolve<IFileSystem>(), Assets, Resolve<IPathResolver>(), x => Warn(x));
        _list.Load(Resolve<IFileSystem>(), Resolve<IPathResolver>(), _isSaving);
        Rebuild();
    }

    void Move(Func<bool> action)
    {
        int page = _list.Page;
        if (!action())
            return;

        if (page == _list.Page) ShowChosen();
        else Rebuild();
    }

    void FollowPointer()
    {
        var position = TryResolve<ICursorManager>()?.Position;
        if (position != null && position == _pointer)
            return;

        _pointer = position;
        if (_pointedRow is { } row)
            Move(() => _list.Choose(row));
    }

    // Where the bar at the bottom has such texts as well. That bar isn't there in the main menu, but its picture is
    static readonly Rectangle HintArea = new(181, 196, 177, 10);
    readonly TextFilter _hint = new(x => { x.Alignment = TextAlignment.Center; return true; });

    static ButtonColorScheme Chosen(ButtonState state) => ButtonTheme.Frameless(state is ButtonState.Normal or ButtonState.ClickedBlurred ? ButtonState.Hover : state);
    static ButtonColorScheme NotChosen(ButtonState state) => ButtonTheme.Frameless(state == ButtonState.Hover ? ButtonState.Normal : state);

    /// <summary>Only one row is light, whether it was chosen by a key or by the mouse</summary>
    void ShowChosen()
    {
        foreach (var (row, button) in _buttons)
            button.Theme = row == _list.Chosen ? Chosen : NotChosen;
        _hint.Source = _list.Chosen < _list.Rows.Count && _list.Rows[_list.Chosen].Info is { } info ? DescribeGameTime(info) : null;
    }

    /// <summary>The number of the place and the name on the left, and at the right edge when it was saved. A name that is too long is cut, the time never is</summary>
    Button BuildRow(int number, string time, int timeWidth)
    {
        var (place, info) = _list.Rows[number];
        var texts = Resolve<ITextManager>();
        int room = MaxSaveSlotWidth - (timeWidth > 0 ? timeWidth + GapBeforeTime : 0);
        var name = texts.Shorten($"{place,2}    {(info == null ? Assets.LoadStringSafe(Base.UAlbionString.NewSavedGame) : info.Name ?? Assets.LoadStringSafe(Base.UAlbionString.UnnamedSave))}", room);
        int height = (int)texts.Measure(new TextBlock(name)).Y;
        IUiElement content = new FixedSize(room, height, new SimpleText(name).NoWrap()) { Position = DialogPositioning.TopLeft };
        if (timeWidth > 0)
            content = new HorizontalStacker(content, new FixedSize(MaxSaveSlotWidth - room, height, new SimpleText(time).NoWrap().Right()) { Position = DialogPositioning.TopLeft });

        return new Button(content)
            .OnClick(() => Close(place))
            .OnHover(() => { _pointedRow = number; FollowPointer(); })
            .OnBlur(() => _pointedRow = null);
    }

    /// <summary>Which day it is in the game, counted from its beginning, and the hour</summary>
    IText DescribeGameTime(SavedGameInfo info) => info.ElapsedTime is { } time
        ? Resolve<ITextFormatter>().Format((TextId)Base.UAlbionString.SaveTimeInGame, $"{(int)time.TotalDays + 1}", $"{time.Hours}:{time.Minutes:D2}")
        : null;

    void Rebuild()
    {
        RemoveAllChildren();
        _buttons.Clear();
        _pointedRow = null;

        // The column with the times is as wide as the widest one on the page
        var (format, formatWithYear) = (Assets.LoadStringSafe(Base.UAlbionString.SaveTime), Assets.LoadStringSafe(Base.UAlbionString.SaveTimeWithYear));
        var times = _list.Visible.ToDictionary(x => x, x => _list.Rows[x].Info?.DescribeTime(DateTime.Now, format, formatWithYear) ?? "");
        var textManager = Resolve<ITextManager>();
        int timeWidth = times.Values.Where(x => x.Length > 0).Select(x => (int)textManager.Measure(new TextBlock(x)).X).DefaultIfEmpty(0).Max();
        foreach (var row in _list.Visible)
            _buttons[row] = BuildRow(row, times[row], timeWidth);

        var elements = new List<IUiElement> { new Spacing(MaxSaveSlotWidth, 0) };
        elements.AddRange(_buttons.OrderBy(x => x.Key).Select(x => x.Value));
        if (_list.PageCount > 1 && _buttons.Count is > 0 and < RowsPerPage) // So that the buttons below stay under the mouse
            elements.Add(new Spacing(0, (RowsPerPage - _buttons.Count) * (int)_buttons.Values.First().GetSize().Y));
        elements.Add(new Spacing(0, 4));

        if (_list.PageCount > 1)
        {
            elements.Add(new HorizontalStacker(
                new Button("<").OnClick(() => Move(() => _list.TurnPage(-1))),
                new Spacing(4, 0),
                new SimpleText($"{_list.Page + 1} / {_list.PageCount}").Center(),
                new Spacing(4, 0),
                new Button(">").OnClick(() => Move(() => _list.TurnPage(1)))));
            elements.Add(new Spacing(0, 4));
        }

        var header = new UiTextBuilder(_stringId).Center().NoWrap();
        elements.Add(new ButtonFrame(new Padding(header, 2)) { State = ButtonState.Pressed });

        var stack = new VerticalStacker(elements);
        AttachChild(new DialogFrame(new Padding(stack, 4, 5, 6, 5)));
        AttachChild(new FixedPosition(HintArea, new UiText(_hint)));
        ShowChosen();
    }
}
