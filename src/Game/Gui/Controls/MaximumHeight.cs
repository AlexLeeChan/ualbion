using System;
using System.Numerics;

namespace UAlbion.Game.Gui.Controls;

/// <summary>As high as its content, but not higher than this</summary>
public class MaximumHeight : UiElement
{
    readonly int _height;

    public MaximumHeight(int height, IUiElement content)
    {
        _height = height;
        AttachChild(content);
    }

    public override Vector2 GetSize()
    {
        var size = base.GetSize();
        return new Vector2(size.X, Math.Min(size.Y, _height));
    }
}
