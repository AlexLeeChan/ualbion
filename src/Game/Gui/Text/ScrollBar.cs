using System;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Formats.Assets;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;

namespace UAlbion.Game.Gui.Text;

public class ScrollBar : UiElement
{
    readonly Func<(int position, int totalHeight, int pageHeight)> _getPosition;
    readonly UiRectangle _rectangle;
    Rectangle _extents;
    int _pointed; // Where the pointer was on it
    bool _isHeld;

    public ScrollBar(CommonColor color, int width, Func<(int position, int totalHeight, int pageHeight)> getPosition)
    {
        _getPosition = getPosition;
        Width = width;
        On<UiLeftClickEvent>(e =>
        {
            if (Scroll == null)
                return;

            e.Propagating = false;
            _isHeld = true;
            ScrollTo(_pointed);
        });
        On<UiLeftReleaseEvent>(_ => _isHeld = false);
        On<UiMouseMoveEvent>(e => { if (_isHeld) ScrollTo(e.Y); });
        _rectangle = AttachChild(new UiRectangle(color));
    }

    public int Width { get; }

    /// <summary>Gets the new position when somebody clicks on the bar or drags it. Without it the bar only shows something</summary>
    public Action<int> Scroll { get; init; }

    // The middle of the handle comes to the pointer
    void ScrollTo(int y)
    {
        var (_, totalHeight, pageHeight) = _getPosition();
        if (_extents.Height > 0)
            Scroll(Math.Clamp((int)((float)(y - _extents.Y) / _extents.Height * totalHeight - pageHeight / 2.0f), 0, Math.Max(0, totalHeight - pageHeight)));
    }

    public override int Selection(Rectangle extents, int order, SelectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        (_extents, _pointed) = (extents, (int)context.UiPosition.Y);
        return base.Selection(extents, order, context);
    }

    protected override int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);

        var (position, totalHeight, pageHeight) = _getPosition();
        _rectangle.MeasureSize = extents.Size;
        _rectangle.DrawSize = new Vector2(Width, extents.Height * (float)pageHeight / totalHeight);

        var rect = new Rectangle(
            extents.X,
            extents.Y + (int)(extents.Height * ((float)position / totalHeight)),
            extents.Width,
            extents.Height);

        return func(_rectangle, rect, order + 1, context);
    }
}