using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>A text over the map. It is at most 18 lines high, longer ones have several pages (Do_text_window)</summary>
public class TextDialog : ModalDialog
{
    const int Width = 320;
    const int MaxTextHeight = 18 * 9;
    const int PortraitWidth = 36;
    readonly TextPager _pager;
    readonly AlbionTaskCore _source = new("TextDialog");
    public AlbionTask Task => _source.UntypedTask;

    public TextDialog(IText text, SpriteId portraitId = default, int depth = 0) : base(DialogPositioning.Top, depth)
    {
        TakesEveryClick = true;
        On<DismissMessageEvent>(_ => GoOn());
        On<UiLeftClickEvent>(e => { GoOn(); e.Propagating = false; });
        On<UiRightClickEvent>(e => { GoOn(); e.Propagating = false; });
        On<CloseWindowEvent>(_ => Close());

        var textSection = new UiText(text, Width - 6 - (portraitId.IsNone ? 0 : PortraitWidth)).Scrollable();
        _pager = AttachChild(new TextPager(textSection));
        var padding = new Padding(new MaximumHeight(MaxTextHeight, textSection), 3, 7);

        UiElement content;
        if (!portraitId.IsNone)
        {
            var portrait = new FixedSize(PortraitWidth, 38,
                new ButtonFrame(new UiSpriteElement(portraitId))
                {
                    State = ButtonState.Pressed,
                    Padding = 0
                });
            content = new HorizontalStacker( new CentreContent(portrait), padding);
        }
        else
            content = padding;

        var stack = new FixedWidth(Width, content);
        AttachChild(new DialogFrame(stack) { Background = DialogFrameBackgroundStyle.DarkTint });
    }

    void GoOn()
    {
        if (!_pager.ShowNextPage())
            Close();
    }

    void Close()
    {
        Remove();
        _source.Complete();
    }
}