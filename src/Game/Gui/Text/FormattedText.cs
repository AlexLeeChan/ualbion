using System;
using System.Collections.Generic;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Text;

/// <summary>A text of the game with values in it, for windows that are built before they are a part of the game</summary>
public class FormattedText(Func<ITextFormatter, IText> build) : UiElement, IText
{
    IText _text;
    public int Version => 1;
    public IEnumerable<TextBlock> GetBlocks() => (_text ??= build(Resolve<ITextFormatter>())).GetBlocks();
    protected override void Subscribed()
    {
        if (Children.Count == 0)
            AttachChild(new UiText(this));
    }
}
