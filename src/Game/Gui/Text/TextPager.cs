using System;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;

namespace UAlbion.Game.Gui.Text;

/// <summary>Leads through a text that is higher than its window: one page after the other, the last one ends with the text (Display_processed_text)</summary>
public class TextPager : Component
{
    const float SecondsPerPage = 0.25f;
    readonly UiText _text;
    int _from;
    int _to;
    float _elapsed;
    bool _isMoving;

    public TextPager(UiText text)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
        On<EngineUpdateEvent>(e =>
        {
            if (!_isMoving)
                return;

            _elapsed += e.DeltaSeconds;
            float t = Math.Min(1.0f, _elapsed / SecondsPerPage);
            _text.ScrollOffset = (int)ApiUtil.Lerp(_from, _to, t);
            _isMoving = t < 1.0f;
        });
    }

    const int LineHeight = 9;

    /// <summary>With the keys. It neither begins nor ends anything</summary>
    public void Scroll(int lines, int pages)
    {
        _isMoving = false;
        _text.ScrollOffset += lines * LineHeight + pages * _text.PageSize;
    }

    /// <summary>Goes on by a page. False if everything has been shown</summary>
    public bool ShowNextPage()
    {
        if (_isMoving) // Whoever is in a hurry gets the page at once, and doesn't lose a part of it
        {
            _isMoving = false;
            _text.ScrollOffset = _to;
            return true;
        }

        if (_text.ScrollOffset >= _text.MaxScrollOffset)
            return false;

        _from = _text.ScrollOffset;
        _to = Math.Min(_text.MaxScrollOffset, _from + _text.PageSize);
        _elapsed = 0;
        _isMoving = true;
        return true;
    }
}
