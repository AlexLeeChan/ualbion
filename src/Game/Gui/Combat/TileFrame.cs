using System.Linq;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Formats.Assets;
using UAlbion.Game.Gui.Controls;

namespace UAlbion.Game.Gui.Combat;

/// <summary>A thin line around a square of the tactical map</summary>
public class TileFrame : UiElement
{
    readonly int _width;
    readonly int _height;

    public TileFrame(int width, int height)
    {
        _width = width;
        _height = height;
        foreach (var size in new[] { new Vector2(width, 1), new Vector2(width, 1), new Vector2(1, height), new Vector2(1, height) })
            AttachChild(new UiRectangle(CommonColor.White) { DrawSize = size, MeasureSize = size });
    }

    public CommonColor Color
    {
        set
        {
            foreach (var side in Children.OfType<UiRectangle>())
                side.Color = value;
        }
    }

    /// <summary>The squares of a row have one frame together</summary>
    public bool HasLeftSide { set => Show(2, value); }
    public bool HasRightSide { set => Show(3, value); }
    void Show(int side, bool isVisible) => ((UiRectangle)Children[side]).DrawSize = isVisible ? new Vector2(1, _height) : Vector2.Zero;

    public override Vector2 GetSize() => new(_width, _height);

    protected override int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func)
    {
        var sides = Children.OfType<UiRectangle>().ToArray();
        int maxOrder = func(sides[0], new Rectangle(extents.X, extents.Y, _width, 1), order + 1, context);
        maxOrder = System.Math.Max(maxOrder, func(sides[1], new Rectangle(extents.X, extents.Y + _height - 1, _width, 1), order + 1, context));
        maxOrder = System.Math.Max(maxOrder, func(sides[2], new Rectangle(extents.X, extents.Y, 1, _height), order + 1, context));
        return System.Math.Max(maxOrder, func(sides[3], new Rectangle(extents.X + _width - 1, extents.Y, 1, _height), order + 1, context));
    }

    // Something to look at, not to click on
    public override int Selection(Rectangle extents, int order, SelectionContext context) => order;
}
