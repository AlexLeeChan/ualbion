using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Menus;

public class PickSaveSlotMenu : ModalDialog
{
    readonly bool _showEmptySlots;
    readonly StringId _stringId;
    const ushort MaxSaveNumber = 99;
    const int SlotsPerPage = 10;
    int _page;

    public PickSaveSlotMenu(bool showEmptySlots, TextId textId, int depth) : this(showEmptySlots, new StringId(textId), depth) { }
    public PickSaveSlotMenu(bool showEmptySlots, StringId stringId, int depth) : base(DialogPositioning.Center, depth)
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

        _showEmptySlots = showEmptySlots;
        _stringId = stringId;
    }

    public event EventHandler<ushort?> Closed;

    void Cancel()
    {
        Remove();
        Closed?.Invoke(this, null);
    }

    void PickSlot(ushort slotNumber)
    {
        Closed?.Invoke(this, slotNumber);
        Remove();
    }

    string BuildSaveFilename(ushort i)
    {
        var pathResolver = Resolve<IPathResolver>();
        // TODO: This path currently exists in two places: here and Game\State\GameState.cs
        return pathResolver.ResolvePath($"$(SAVES)/SAVE.{i:D3}");
    }

    const int MaxSaveSlotWidth = 280;
    const int GapBeforeTime = 8;
    protected override void Subscribed() => Rebuild();

    // Where the bar at the bottom has such texts as well. That bar isn't there in the main menu, but its picture is
    static readonly Rectangle HintArea = new(181, 196, 177, 10);
    readonly TextFilter _hint = new(x => { x.Alignment = TextAlignment.Center; return true; });

    /// <summary>The number and the name on the left, and at the right edge when it was saved. A name that is too long is cut, the time never is</summary>
    Button BuildRow(ushort slot, SavedGameInfo info, string time, int timeWidth)
    {
        var texts = Resolve<ITextManager>();
        int room = MaxSaveSlotWidth - (timeWidth > 0 ? timeWidth + GapBeforeTime : 0);
        var name = texts.Shorten($"{slot,2}    {info.Name ?? Assets.LoadStringSafe(Base.UAlbionString.UnnamedSave)}", room);
        int height = (int)texts.Measure(new TextBlock(name)).Y;
        IUiElement content = new FixedSize(room, height, new SimpleText(name).NoWrap()) { Position = DialogPositioning.TopLeft };
        if (timeWidth > 0)
            content = new HorizontalStacker(content, new FixedSize(MaxSaveSlotWidth - room, height, new SimpleText(time).NoWrap().Right()) { Position = DialogPositioning.TopLeft });

        return new Button(content) { Theme = ButtonTheme.Frameless }
            .OnClick(() => PickSlot(slot))
            .OnHover(() => _hint.Source = DescribeGameTime(info))
            .OnBlur(() => _hint.Source = null);
    }

    /// <summary>Which day it is in the game, counted from its beginning, and the hour</summary>
    IText DescribeGameTime(SavedGameInfo info) => info.ElapsedTime is { } time
        ? Resolve<ITextFormatter>().Format((TextId)Base.UAlbionString.SaveTimeInGame, $"{(int)time.TotalDays + 1}", $"{time.Hours}:{time.Minutes:D2}")
        : null;

    // Pages beyond the first only appear when needed: the save dialog always offers all
    // 99 slots; the load dialog pages up to the highest slot that actually has a file.
    int PageCount(IFileSystem disk)
    {
        if (_showEmptySlots)
            return (MaxSaveNumber + SlotsPerPage - 1) / SlotsPerPage;

        int highest = 0;
        for (ushort i = 1; i <= MaxSaveNumber; i++)
            if (disk.FileExists(BuildSaveFilename(i)))
                highest = i;
        return Math.Max(1, (highest + SlotsPerPage - 1) / SlotsPerPage);
    }

    void Rebuild()
    {
        RemoveAllChildren();
        _hint.Source = null;
        var disk = Resolve<IFileSystem>();
        int pageCount = PageCount(disk);
        if (_page >= pageCount) _page = pageCount - 1;
        if (_page < 0) _page = 0;

        IText BuildEmptySlotText(int x) =>
            new DynamicText(() =>
            {
                var textFormatter = Resolve<ITextFormatter>();
                var block = textFormatter
                    .Ink(Base.Ink.Gray)
                    .Format(Base.SystemText.MainMenu_EmptyPosition)
                    .GetBlocks().Single();
                block.Text = $"{x,2}    {block.Text}";
                return [block];
            });

        // The column with the times is as wide as the widest one on the page
        var saves = new Dictionary<ushort, (SavedGameInfo Info, string Time)>();
        var first = (ushort)(_page * SlotsPerPage + 1);
        var last = (ushort)Math.Min(first + SlotsPerPage - 1, MaxSaveNumber);
        for (ushort i = first; i <= last; i++)
            if (SavedGameInfo.Load(disk, BuildSaveFilename(i)) is { } info)
                saves[i] = (info, info.DescribeTime(DateTime.Now, Assets.LoadStringSafe(Base.UAlbionString.SaveTime), Assets.LoadStringSafe(Base.UAlbionString.SaveTimeWithYear)));

        var textManager = Resolve<ITextManager>();
        int timeWidth = saves.Values.Where(x => x.Time.Length > 0).Select(x => (int)textManager.Measure(new TextBlock(x.Time)).X).DefaultIfEmpty(0).Max();
        var buttons = new List<IUiElement>();
        for (ushort i = first; i <= last; i++)
        {
            if (saves.TryGetValue(i, out var save))
            {
                buttons.Add(BuildRow(i, save.Info, save.Time, timeWidth));
            }
            else if (_showEmptySlots)
            {
                var text = BuildEmptySlotText(i);
                ushort slotNumber = i;
                buttons.Add(new ConversationOption(text, MaxSaveSlotWidth, null, () => PickSlot(slotNumber)));
            }
        }

        var elements = new List<IUiElement> { new Spacing(MaxSaveSlotWidth, 0) };
        elements.AddRange(buttons);
        elements.Add(new Spacing(0, 4));

        if (pageCount > 1)
        {
            elements.Add(new HorizontalStacker(
                new Button("<").OnClick(() => { if (_page > 0) { _page--; Rebuild(); } }),
                new Spacing(4, 0),
                new SimpleText($"{_page + 1} / {pageCount}").Center(),
                new Spacing(4, 0),
                new Button(">").OnClick(() => { if (_page < pageCount - 1) { _page++; Rebuild(); } })));
            elements.Add(new Spacing(0, 4));
        }

        var header = new UiTextBuilder(_stringId).Center().NoWrap();
        elements.Add(new ButtonFrame(new Padding(header, 2)) { State = ButtonState.Pressed });

        var stack = new VerticalStacker(elements);
        AttachChild(new DialogFrame(new Padding(stack, 4, 5, 6, 5)));
        AttachChild(new FixedPosition(HintArea, new UiText(_hint)));
    }
}
