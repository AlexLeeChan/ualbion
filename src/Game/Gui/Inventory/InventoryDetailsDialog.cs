using System;
using System.Linq;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Inventory;

public class InventoryDetailsDialog : ModalDialog
{
    /*---------------- item name (yellow) ---------------\
    |/--------------\ Type        Normal                 |
    ||              | Weight      1100 g                 |
    ||              | Damage      0                      |
    ||   ITEM PIC   | Protection  1                      |
    ||              | -----------------------------------|
    ||              | Can be used by:                    |
    |\--------------/ Pilot               Oqulo Kamulos  |
    |                 Scientist           Warrior        |
    |                 Druid                              |
    |                 Enlightened One                    |
    |                 Technician                         |
    \---------------------------------------------------*/
#pragma warning disable CA1506 // '.ctor' is coupled with '41' different types from '12' different namespaces. Rewrite or refactor the code to decrease its class coupling below '41'.
    public InventoryDetailsDialog(ItemData item, IReadOnlyItemSlot slot, int depth = 1) : base(DialogPositioning.Center, depth)
    {
        ArgumentNullException.ThrowIfNull(item);
        TakesEveryClick = true; // It only informs. In the original the right button and "OK" do it
        On<UiLeftClickEvent>(e => { Close(); e.Propagating = false; });
        On<UiRightClickEvent>(e => { Close(); e.Propagating = false; });
        On<DismissMessageEvent>(_ => Close());

        // What a curse does can be seen as soon as somebody has examined the thing by magic. Until then it looks harmless
        bool isKnown = ((slot?.Flags ?? 0) & ItemSlotFlags.ExtraInfo) != 0;
        bool isCursed = isKnown && (slot.Flags & ItemSlotFlags.Cursed) != 0;
        var (sign, ink) = isCursed ? (-1, Base.Ink.YellowOrange) : (1, Base.Ink.White);

        var heading = new Header(item.Name, 0, Base.Ink.Yellow);
        var itemPic = new UiSpriteElement(item.Icon)
        {
            SubId = item.IconSubId,
            Flags = SpriteFlags.GradientPixels
        };

        var picFrame = new FixedSize(64, 64, new GroupingFrame(itemPic))
        {
            Position = DialogPositioning.Top
        };

        var attribStack = new HorizontalStacker(
            new VerticalStacker(
                new UiTextBuilder(Base.SystemText.Examine1_Type).NoWrap(),
                new UiTextBuilder(Base.SystemText.Examine1_Weight).NoWrap(),
                new UiTextBuilder(Base.SystemText.Examine1_Damage).NoWrap().Ink(ink),
                new UiTextBuilder(Base.SystemText.Examine1_Protection).NoWrap().Ink(ink)
            ),
            new Spacing(2, 0),
            new VerticalStacker(
                new UiTextBuilder(Describe.DescribeItemType(item.TypeId)).NoWrap(),
                new FormattedText(tf => tf.NoWrap().Format(Base.SystemText.Examine1_NG, (int)item.Weight)),
                new SimpleText((sign * item.Damage).ToString()).NoWrap().Ink(ink), // i18n
                new SimpleText((sign * item.Protection).ToString()).NoWrap().Ink(ink) // i18n
            )
        );

        var classElements =
            Enum.GetValues<PlayerClass>()
                .Where(x => item.Class.IsAllowed(x))
                .Select(x => (IUiElement)new UiTextBuilder(Describe.DescribePlayerClass(x)).NoWrap())
                .ToArray();

        var classStack = new HorizontalStacker(
            new VerticalStacker(classElements.Take(5).ToArray()),
            new Spacing(2, 0),
            new VerticalStacker(classElements.Skip(5).ToArray())
        );

        var stack = new VerticalStacker(
            heading,
            new Spacing(0, 2),
            new HorizontalStacker(
                picFrame,
                new Spacing(4, 0),
                new VerticalStacker(
                    attribStack,
                    new Spacing(0, 2),
                    new Divider(CommonColor.Yellow4),
                    new Spacing(0, 2),
                    new UiTextBuilder(Base.SystemText.Misc_CanBeUsedBy),
                    classStack
                )
            ),
            new Spacing(0, 2),
            BuildButtons(isKnown)
        );

        AttachChild(new DialogFrame(new Padding(stack, 6)) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }
#pragma warning restore CA1506 // '.ctor' is coupled with '41' different types from '12' different namespaces. Rewrite or refactor the code to decrease its class coupling below '41'.

    IUiElement BuildButtons(bool isKnown)
    {
        var ok = new FixedSize(52, 13, new Button(Base.SystemText.MsgBox_OK) { DoubleFrame = true }.OnClick(Close));
        if (!isKnown)
            return ok;

        var more = new Button(Base.SystemText.Examine1_More) { DoubleFrame = true }
            .OnHover(() => Raise(new HoverTextEvent(Resolve<ITextFormatter>().Format(Base.SystemText.Examine1_MoreInformation))))
            .OnBlur(() => Raise(new HoverTextEvent(null)))
            .OnClick(() => MoreWanted?.Invoke(this, EventArgs.Empty));
        return new HorizontalStacker(ok, new Spacing(8, 0), new FixedSize(52, 13, more));
    }

    void Close()
    {
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler<EventArgs> Closed;
    /// <summary>The second page</summary>
    public event EventHandler<EventArgs> MoreWanted;
}
