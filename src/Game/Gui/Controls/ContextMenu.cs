using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Config;
using UAlbion.Game.Events;

namespace UAlbion.Game.Gui.Controls;

public class ContextMenu : Dialog
{
    ContextMenuEvent _event;
    bool _wasClockRunning;
    Vector2 _uiPosition;
    bool _isPointed; // Is the pointer on the menu?

    public ContextMenu() : base(DialogPositioning.TopLeft, int.MaxValue)
    {
        On<ContextMenuEvent>(Display);
        On<CloseWindowEvent>(_ => Display(null));

        // Beside it a click closes it and does nothing else. In the original only the right button does that (Close_Window_object), and also on the menu
        On<UiLeftClickEvent>(e => CloseByClick(e, !_isPointed)); // On the heading it does nothing, and nothing to what is under the menu either
        On<UiRightClickEvent>(e => CloseByClick(e, true));
        On<SessionEndingEvent>(_ =>
        {
            _wasClockRunning = false; // The clock of the next game is none of its business
            Display(null); // It belongs to the game that ends
        });
    }

    public override int Selection(Rectangle extents, int order, SelectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Just the default condition without the extents check, as the use of a fixed position stack means the extents passed in are ignored.
        _isPointed = false;
        var maxOrder = DoLayout(extents, order, context, SelectChildDelegate);
        context.AddHit(order, this);
        return maxOrder;
    }

    protected override int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);

        int maxOrder = order;
        foreach (var child in Children)
        {
            if (child is not IUiElement { IsActive: true } childElement)
                continue;

            var size = childElement.GetSize();
            var childExtents = Place(_uiPosition, (int)size.X, (int)size.Y);
            if (context is SelectionContext selection)
                _isPointed |= childExtents.Contains((int)selection.UiPosition.X, (int)selection.UiPosition.Y);

            maxOrder = Math.Max(maxOrder, func(childElement, childExtents, order + 1, context));
        }
        return maxOrder;
    }

    // The menu begins at the pointer. Where there is no room it is pushed as far as needed, so that it lies on the screen as a whole and
    // leaves the texts in the right half of the status bar free, as in the original (Do_PUM)
    const int TextsX = 181;
    const int TextsY = 195;

    static Rectangle Place(Vector2 position, int width, int height)
    {
        var screen = UiConstants.UiExtents;
        int x = Math.Min((int)position.X, screen.Right - width);
        int y = Math.Min((int)position.Y, screen.Bottom - height);
        if (y + height >= TextsY && x + width >= TextsX)
            y = TextsY - height - 1;

        return new Rectangle(Math.Max(x, 0), Math.Max(y, 0), width, height);
    }

    void CloseByClick(ICancellableEvent e, bool isBeside)
    {
        if (_event == null)
            return;

        e.Propagating = false;
        if (isBeside)
            Display(null);
    }

    void OnButton(ContextMenuOption option, bool keepOpen)
    {
        if (!keepOpen)
            Close();

        if (option.Event != null)
            _ = WithFrozenClock((this, option), static x => x.Item1.RaiseA(x.option.Event));
    }

    void Close()
    {
        RemoveAllChildren();
        _event = null;
        Raise(new HoverTextEvent(null)); // Why something was not possible, as with every window of the original (Exit_Window_object)
        Raise(new PopInputModeEvent());
        if (_wasClockRunning)
            Raise(StartClockEvent.Instance);
    }

    void Display(ContextMenuEvent contextMenuEvent)
    {
        if (_event != null)
            Close();

        if (contextMenuEvent == null)
            return;

        // Nobody moves while it is open, as in the original (Do_PUM)
        _wasClockRunning = TryResolve<IClock>()?.IsRunning ?? false;
        if (_wasClockRunning)
            Raise(StopClockEvent.Instance);

        _event = contextMenuEvent;
        _uiPosition = contextMenuEvent.UiPosition;

        var optionElements = new List<IUiElement>();
        ContextMenuGroup? lastGroup = null;
        foreach (var option in _event.Options)
        {
            lastGroup ??= option.Group;
            if(lastGroup != option.Group)
                optionElements.Add(new Spacing(0, 2));
            lastGroup = option.Group;

            var option1 = option;
            optionElements.Add(new Button(option.Text).OnClick(() => OnButton(option1, option1.Disabled)));
        }

        var elements = new List<IUiElement>
        {
            new Spacing(0, 2),
            new HorizontalStacker(new Spacing(5, 0), new BoldHeader(_event.Heading), new Spacing(5, 0)),
            new Divider(CommonColor.Yellow3),
            new Padding(new VerticalStacker(optionElements), 0, 2)
        };

        var frame = new DialogFrame(new VerticalStacker(elements));
        AttachChild(frame);
        Raise(new PushInputModeEvent(InputMode.ContextMenu));
    }
}

/*
Map objects:
    Environment (header)
    divider
    Examine (white)
    Take (white)
    Manipulate (white)
    gap
    Rest (if restable map)
    Main menu (yellow)

NPC
    Person (header)
    divider
    Talk to (white)
    Main menu (yellow)

Dungeon objects:
    Environment (header)
    divider
    Examine (if examinable object)
    gap
    Map (yellow)
    Rest (yellow, if restable map)
    Main menu (yellow)

Status bar:
    Tom (header)
    divider
    Character screen (white)
    Use magic (white, if has magic)
    Make leader (white, if multiple players & not leader)
    Talk to (if not Tom)

Inventory:
    Gold / Rations (header)
    divider
    Throw away (white)

    item name (header)
    divider
    Drop (white)
    Examine (white)

Combat:
    Player
        Drirr (header)
        divider
        Do nothing (white)
        attack (white)
        Move (white)
        Use magic (white, if capable)
        Use magic item (white)
        Flee (if on bottom row)
        gap
        Advance party (white)
        gap
        Observe (yellow)
        Main menu (yellow)
    Enemy or empty
        Combat (header)
        divider
        Observe (yellow)
        Main menu (yellow)
*/
