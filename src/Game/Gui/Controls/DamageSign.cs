using System.Globalization;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Formats.Ids;
using UAlbion.Game.Gui.Text;

namespace UAlbion.Game.Gui.Controls;

/// <summary>The star with the number of life points that somebody has just lost (or, in another colour, got back)</summary>
public class DamageSign : UiElement
{
    const int Size = 32;
    const int TextY = 14;
    readonly UiSpriteElement _star;
    readonly SimpleText _number;
    readonly int _offsetY; // Compared with the place that the layout gives it

    public DamageSign(int offsetY = 0)
    {
        _offsetY = offsetY;
        _star = AttachChild(new UiSpriteElement((SpriteId)Base.CoreGfx.CharEffect1));
        _number = AttachChild(new SimpleText(string.Empty));
        IsActive = false;
    }

    public void Show(int amount, bool isHealing = false)
    {
        _star.Id = (SpriteId)(isHealing ? Base.CoreGfx.CharEffect2 : Base.CoreGfx.CharEffect1);
        var text = amount.ToString(CultureInfo.InvariantCulture);
        if (_number.Text != text)
            _number.Text = text;
        IsActive = true;
    }

    public override Vector2 GetSize() => new(Size, Size);

    protected override int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func)
    {
        order = func(_star, new Rectangle(extents.X, extents.Y + _offsetY, Size, Size), order + 1, context);
        var size = _number.GetSize();
        return func(_number, new Rectangle(extents.X + (Size - (int)size.X) / 2, extents.Y + _offsetY + TextY, (int)size.X, (int)size.Y), order + 1, context);
    }

    // Something to look at, not to click on
    public override int Selection(Rectangle extents, int order, SelectionContext context) => order;
}
