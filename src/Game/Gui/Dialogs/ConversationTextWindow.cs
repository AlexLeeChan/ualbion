using System;
using System.Diagnostics;
using UAlbion.Api.Eventing;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

public class ConversationTextWindow : ModalDialog
{
    readonly TextSourceWrapper _text = new();
    readonly UiText _uiText;
    readonly TextPager _pager;
    AlbionTaskCore _source;

    public ConversationTextWindow(int depth) : base(DialogPositioning.Bottom, depth)
    {
        TakesEveryClick = true;
        On<UiLeftClickEvent>(e => { Complete(); e.Propagating = false; });
        On<UiRightClickEvent>(e => { Complete(); e.Propagating = false; });
        On<DismissMessageEvent>(_ => Complete());
        On<ScrollWindowEvent>(e => _pager.Scroll(e.Lines, e.Pages));

        _uiText = new UiText(_text).Scrollable();
        _pager = AttachChild(new TextPager(_uiText));

        // Transparent background, scrollable
        var content = new FixedSize(248, 159, new Padding(_uiText, 3));
        var frame = new DialogFrame(content) { Background = DialogFrameBackgroundStyle.DarkTint };
        AttachChild(frame);
    }

    public void Show(IText text, BlockId? blockFilter)
    {
        _uiText.BlockFilter = blockFilter;
        _text.Source = text;
    }

    public AlbionTask Closed()
    {
        Debug.Assert(_source == null, "Tried to start a new text window wait before the last one was completed");
        _source = new AlbionTaskCore("ConversationTextWindow");
        return _source.UntypedTask;
    }

    void Complete()
    {
        if (_pager.ShowNextPage())
            return;

        var source = _source;
        _source = null;
        source?.Complete();
    }
}
