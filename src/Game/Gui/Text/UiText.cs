using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Text;

public class UiText : UiElement
{
    const int ScrollBarWidth = 4;
    const int ScrollWheelSpeed = 5; // UI pixels per scroll-wheel delta

    readonly IText _source;
    Rectangle _lastExtents = UiConstants.UiExtents; // Initial GetSize should give the constraint-free dimensions.
    int _lastVersion;
    BlockId? _blockFilter;
    int _totalHeight;
    int _scrollOffset;
    bool _isScrollable;

    // public UiText() => RegisterEvents();

    public UiText(IText source, int? maxWidth = null)
    {
        RegisterEvents();
        _source = source;
        if (maxWidth.HasValue)
            _lastExtents = new Rectangle(_lastExtents.X, _lastExtents.Y, maxWidth.Value, _lastExtents.Height);
    }

    // Nobody tells a text of a hidden window that the language was changed
    protected override void Subscribed() => _lastVersion = 0;

    void RegisterEvents()
    {
        On<BackendChangedEvent>(_ => _lastVersion = 0);
        On<LanguageChangedEvent>(_ => _lastVersion = 0); // Force a rebuild on next render
        On<UiScrollEvent>(OnScroll);
    }

    public int ScrollOffset // In pages
    {
        get => _scrollOffset;
        set => _scrollOffset = Math.Clamp(value, 0, MaxScrollOffset);
    }

    public int PageSize => _lastExtents.Height;
    public int MaxScrollOffset => Math.Max(0, _totalHeight - _lastExtents.Height);


    public override string ToString() => $"UiText source:\"{_source}\"";
    // public UiText Source(IText source) { _source = source; _lastVersion = 0; return this; }
    public UiText Scrollable() { _isScrollable = true; return this; }
    public UiText Filter(BlockId? filter) { _blockFilter = filter; return this; }
    public BlockId? BlockFilter
    {
        get => _blockFilter;
        set
        {
            if (_blockFilter == value)
                return;

            _blockFilter = value;
            _lastVersion = 0;
        }
    }

    void OnScroll(UiScrollEvent e)
    {
        if (!_isScrollable)
            return;

        ScrollOffset -= e.Delta * ScrollWheelSpeed;
    }

    /// <summary>How high a text is in lines of this width, without drawing it anywhere</summary>
    public static int GetHeight(ITextManager textManager, IText text, int width)
    {
        ArgumentNullException.ThrowIfNull(textManager);
        ArgumentNullException.ThrowIfNull(text);
        return BuildLines(textManager, new Rectangle(0, 0, width, 0), text.GetBlocks(), false).Sum(x => x.Height); // The lines are never attached, so they have no letters
    }

    static IEnumerable<UiTextLine> BuildLines(ITextManager textManager, Rectangle extents, IEnumerable<TextBlock> blocks, bool isCut)
    {
        var line = new UiTextLine(isCut ? extents : null);
        foreach (var word in textManager.SplitBlocksToSingleWords(blocks))
        {
            var block = word;
            var size = textManager.Measure(block);
            bool forceNewLine = (block.ArrangementFlags & TextArrangementFlags.ForceNewLine) != 0;
            if (forceNewLine)
            {
                yield return line;
                line = new UiTextLine(isCut ? extents : null);
            }

            while ((line.Width > 0 || block.Text.Length > 1) && line.Width + size.X > extents.Width)
            {
                if (!forceNewLine && string.IsNullOrWhiteSpace(block.Text))
                    break;

                var parts = SplitWord(textManager, block, extents.Width - line.Width);
                if (parts == null && line.Width == 0) // Wherever it is, there is no room for it
                    break;

                if (parts is var (first, rest))
                {
                    line.Add(first, textManager.Measure(first));
                    block = rest;
                    size = textManager.Measure(block);
                }

                yield return line;
                line = new UiTextLine(isCut ? extents : null);
            }

            if (line.Width > 0 && line.Width + size.X > extents.Width) // A space at the end
                continue;

            line.Add(WithoutSoftHyphens(block), size);
        }
        yield return line;
    }

    static TextBlock WithText(TextBlock block, string text) => new(block.BlockId, text)
    {
        Alignment = block.Alignment,
        InkId = block.InkId,
        Style = block.Style,
        ArrangementFlags = block.ArrangementFlags & ~TextArrangementFlags.ForceNewLine
    };

    static TextBlock WithoutSoftHyphens(TextBlock block)
    {
        if (block.Text.Contains(Tokeniser.SoftHyphen, StringComparison.Ordinal))
            block.Text = block.Text.Replace($"{Tokeniser.SoftHyphen}", "", StringComparison.Ordinal);
        return block;
    }

    /// <summary>
    /// As much of a word as there is room for in the line, and the rest of it. As in the original a word can be broken behind its own
    /// hyphens and slashes and wherever the text has a place for a new one. We don't tear numbers apart.
    /// </summary>
    static (TextBlock First, TextBlock Others)? SplitWord(ITextManager textManager, TextBlock block, int width)
    {
        if ((block.ArrangementFlags & TextArrangementFlags.NoWrap) != 0)
            return null;

        var text = block.Text;
        for (int i = text.Length - 2; i > 0; i--)
        {
            bool isSoft = text[i] == Tokeniser.SoftHyphen;
            if (!isSoft && !(text[i] is '-' or '/' && char.IsLetter(text[i - 1]) && char.IsLetter(text[i + 1])))
                continue;

            var first = WithoutSoftHyphens(WithText(block, isSoft ? text[..i] + "-" : text[..(i + 1)]));
            if (textManager.Measure(first).X <= width)
                return (first, WithText(block, text[(i + 1)..]));
        }

        return null;
    }

    void Rebuild(Rectangle extents)
    {
        if (_source == null || extents == _lastExtents && _source.Version <= _lastVersion)
            return;

        _lastVersion = _source.Version;
        _lastExtents = extents;

        RemoveAllChildren();

        var filtered = _source.GetBlocks().Where(x => _blockFilter == null || x.BlockId == _blockFilter);
        _totalHeight = 0;
        var textManager = Resolve<ITextManager>();
        var lines = BuildLines(textManager, extents, filtered, false).ToList();
        _totalHeight = lines.Sum(x => x.Height);
        if (_isScrollable && _totalHeight > extents.Height) // Only what has to be scrolled is cut at the edges, the accents of capitals stick out a little
            lines = BuildLines(textManager, extents, filtered, true).ToList();

        foreach (var line in lines)
            AttachChild(line);

        if (_isScrollable && _totalHeight > extents.Height)
        {
            AttachChild(new ScrollBar(
                CommonColor.BlueGrey1,
                ScrollBarWidth,
                () => (_scrollOffset, _totalHeight, _lastExtents.Height)) { Scroll = x => ScrollOffset = x });
        }
        else _scrollOffset = 0;
    }

    public override Vector2 GetSize()
    {
        Rebuild(_lastExtents);

        Vector2 size = Vector2.Zero;
        foreach (var child in Children)
        {
            if (child is not IUiElement { IsActive: true } childElement)
                continue;

            var childSize = childElement.GetSize();
            if (childSize.X > size.X)
                size.X = childSize.X;

            size.Y += childSize.Y;
        }

        return size;
    }

    protected override int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);

        Rebuild(extents);

        int maxOrder = order;
        var offset = -_scrollOffset;
        foreach (var child in Children)
        {
            if (child is UiTextLine line)
            {
                var lineExtents = new Rectangle(extents.X, extents.Y + offset, extents.Width, line.Height);
                maxOrder = Math.Max(maxOrder, func(line, lineExtents, order + 1, context));
                offset += line.Height;
            }
            else if (child is ScrollBar scrollBar)
            {
                var scrollExtents = new Rectangle(extents.Right - scrollBar.Width, extents.Y, scrollBar.Width, extents.Height);
                maxOrder = Math.Max(maxOrder, func(scrollBar, scrollExtents, order + 1, context));
            }
        }

        return maxOrder;
    }
}