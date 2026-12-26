using System;
using System.Linq;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Inventory;

/// <summary>
/// The second page about a thing that has been examined by magic: which skills it lowers, which values it raises and which spell is in it
/// (EXAMITEM.C). A cursed one lowers what it would raise.
/// </summary>
public class InventoryMoreDetailsDialog : ModalDialog
{
    public InventoryMoreDetailsDialog(ItemData item, IReadOnlyItemSlot slot, IText spellName, int depth = 2) : base(DialogPositioning.Center, depth)
    {
        ArgumentNullException.ThrowIfNull(item);
        TakesEveryClick = true; // It only informs. In the original the right button and "OK" do it
        On<UiLeftClickEvent>(e => { Close(); e.Propagating = false; });
        On<UiRightClickEvent>(e => { Close(); e.Propagating = false; });
        On<DismissMessageEvent>(_ => Close());
        ArgumentNullException.ThrowIfNull(slot);

        bool isCursed = (slot.Flags & ItemSlotFlags.Cursed) != 0;
        int sign = isCursed ? -1 : 1;
        var ink = isCursed ? Base.Ink.YellowOrange : Base.Ink.White;

        // A name and a value, or "None"
        IUiElement change(TextId name, int value, Base.Ink color) => new FormattedText(tf => value == 0
            ? tf.NoWrap().Ink(color).Format(Base.SystemText.Examine2_None)
            : Line($"{ToString(tf.Format(name))} {value:+0;-0}", color));

        var names = new VerticalStacker(
            Name(Base.SystemText.Examine2_SkillTax1),
            Name(Base.SystemText.Examine2_SkillTax2),
            Name(Base.SystemText.Examine2_LPMaximumBonus),
            Name(Base.SystemText.Examine2_SPMaximumBonus),
            Name(Base.SystemText.Examine2_AttributeBonus),
            Name(Base.SystemText.Examine2_SkillBonus));

        var values = new VerticalStacker(
            change(Describe.DescribeSkill(item.SkillTax1Type), -item.SkillTax1, Base.Ink.White),
            change(Describe.DescribeSkill(item.SkillTax2Type), -item.SkillTax2, Base.Ink.White),
            new FormattedText(_ => Line($"{sign * item.LpMaxBonus:+0;-0;+0}", ink)),
            new FormattedText(_ => Line($"{sign * item.SpMaxBonus:+0;-0;+0}", ink)),
            change(Describe.DescribeAttribute(item.AttributeType), sign * item.AttributeBonus, ink),
            change(Describe.DescribeSkill(item.SkillType), sign * item.SkillBonus, ink));

        if (spellName != null)
        {
            names = new VerticalStacker(names, Name(Base.SystemText.Examine2_Spell, Base.Ink.Yellow), Name(Base.SystemText.Examine2_Enchantments, Base.Ink.Yellow));
            values = new VerticalStacker(values,
                new FormattedText(_ => Line($"{ToString(spellName)} ({slot.Charges})", Base.Ink.Yellow)),
                new FormattedText(_ => Line($"{slot.Enchantment} / {item.MaxEnchantmentCount}", Base.Ink.Yellow)));
        }

        var stack = new VerticalStacker(
            new HorizontalStacker(names, new Spacing(6, 0), values),
            new Spacing(0, 4),
            new FixedSize(52, 13, new Button(Base.SystemText.MsgBox_OK) { DoubleFrame = true }.OnClick(Close)));

        AttachChild(new DialogFrame(new Padding(stack, 6)) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }

    static UiTextBuilder Name(Base.SystemText text, Base.Ink ink = Base.Ink.White) => new UiTextBuilder(text).NoWrap().Ink(ink);
    static string ToString(IText text) => string.Concat(text.GetBlocks().Select(x => x.Text));
    static LiteralText Line(string text, Base.Ink ink) => new(new TextBlock(text) { InkId = ink, ArrangementFlags = TextArrangementFlags.NoWrap });

    void Close()
    {
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler<EventArgs> Closed;
}
