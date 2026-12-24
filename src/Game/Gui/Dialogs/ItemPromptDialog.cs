using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Core;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>
/// Lets the player choose one of the things somebody carries. Those which can't be chosen are red, and say why when
/// they are clicked.
/// </summary>
public class ItemPromptDialog : ModalDialog
{
    const int Columns = 11;
    const int Rows = 3;

    readonly IReadOnlyList<ItemPromptOption> _options;
    readonly ITextFormatter _tf;

    public event EventHandler Closed;
    public int Result { get; private set; } = -1;
    public IReadOnlyList<ItemPromptOption> Options => _options;

    public ItemPromptDialog(ITextFormatter tf, int depth, StringId prompt, IReadOnlyList<ItemPromptOption> options)
        : base(DialogPositioning.Center, depth)
    {
        _tf = tf;
        _options = options;

        On<DismissMessageEvent>(_ => Close());
        On<CloseWindowEvent>(_ => Close());
        On<UiRightClickEvent>(e => { Close(); e.Propagating = false; });
        On<RespondEvent>(e =>
        {
            if (e.Option >= 1 && e.Option <= _options.Count)
                Choose(e.Option - 1);
        });

        var rows = Enumerable.Range(0, Rows)
            .Select(y => (IUiElement)new HorizontalStacker(Enumerable.Range(y * Columns, Columns).Select(BuildSlot).ToArray()))
            .ToArray();

        AttachChild(new DialogFrame(new Padding(new VerticalStacker(
            new ButtonFrame(new VerticalStacker(rows)) { Theme = ButtonTheme.InventoryOuterFrame, Padding = -1 },
            new Spacing(0, 5),
            new FixedSizePanel(187, 30, new UiTextBuilder(prompt))), 6)));
    }

    protected override void Unsubscribed()
    {
        base.Unsubscribed();
        Raise(new PopInputModeEvent());
    }

    IUiElement BuildSlot(int index)
    {
        var option = index < _options.Count ? _options[index] : null;
        var picture = new UiSpriteElement(SpriteId.None);
        var broken = new UiSpriteElement(Base.CoreGfx.UiBroken) { IsActive = option != null && (option.Slot.Flags & ItemSlotFlags.Broken) != 0 };
        var amount = new SimpleText(option?.Slot.Amount > 1 ? option.Slot.Amount.ToString() : "").Right();

        var button = new Button(new FixedPositionStacker()
            .Add(new LayerStacker(picture, broken), 1, 1, 16, 16)
            .Add(amount, 0, 20 - 9, 16, 9))
        {
            Padding = -1,
            Margin = 0,
            Theme = option == null || option.Refusal.IsNone ? ButtonTheme.InventorySlot : ButtonTheme.RefusedSlot
        };

        if (option != null)
        {
            var item = new Lazy<ItemData>(() => Assets.LoadItem(option.Slot.Item));
            button
                .OnClick(() => Choose(index))
                .OnHover(() => Raise(new HoverTextEvent(_tf.Format(item.Value.Name))))
                .OnBlur(() => Raise(new HoverTextEvent(null)));
            _pictures.Add((picture, item));
        }

        return new FixedSize(16, 20, button);
    }

    readonly List<(UiSpriteElement, Lazy<ItemData>)> _pictures = [];
    protected override void Subscribed()
    {
        base.Subscribed();
        Raise(new PushInputModeEvent(InputMode.Question)); // Otherwise the keys would belong to the map behind it, and Escape opens the main menu there
        foreach (var (picture, item) in _pictures)
        {
            picture.Id = item.Value.Icon;
            picture.SubId = item.Value.IconSubId;
        }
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

    void Close()
    {
        Raise(new HoverTextEvent(null)); // Reasons why something can't be chosen don't matter any more
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }
}
