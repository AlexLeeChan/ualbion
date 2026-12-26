using System;
using UAlbion.Game.Entities;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Text;

public static class TextManagerExtensions
{
    /// <summary>What there is room for in one line. If that isn't all, it ends with three dots</summary>
    public static string Shorten(this ITextManager textManager, string text, int width)
    {
        ArgumentNullException.ThrowIfNull(textManager);
        text ??= "";
        if (textManager.Measure(new TextBlock(text)).X <= width)
            return text;

        for (int length = text.Length - 1; length > 0; length--)
        {
            var part = text[..length].TrimEnd() + "\u2026";
            if (textManager.Measure(new TextBlock(part)).X <= width)
                return part;
        }

        return "";
    }
}
