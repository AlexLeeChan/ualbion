using System;
using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>
/// Show a yes/no dialog box. These should only be created by DialogManager, if any code
/// needs to prompt the player for a yes/no answer it should raise a YesNoPromptEvent.
/// </summary>
class YesNoMessageBox : QuestionDialog
{
    readonly bool _isMandatory;

    void OnButton(bool isYes)
    {
        Result = isYes;
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    static TextFilter BuildButtonText(IText text, int? block, TextId standard, ITextFormatter textFormatter) =>
        new(x => { x.Alignment = TextAlignment.Center; return true; })
        {
            Source = block is { } number
                ? new TextFilter(x => (int)x.BlockId == number) { Source = text }
                : textFormatter.Format(standard)
        };

    public YesNoMessageBox(IText text, int depth, ITextFormatter textFormatter, bool isMandatory = false) : base(DialogPositioning.Center, depth)
    {
        _isMandatory = isMandatory;
        var body = new TextFilter(x => x.BlockId == BlockId.MainText) { Source = text };

        // Some questions of the maps and conversations bring their own answers, in the blocks 0 and 1 of the text. One alone doesn't count
        var blocks = text.GetBlocks().Select(x => (int)x.BlockId).ToHashSet();
        bool hasAnswers = blocks.Contains(0) && blocks.Contains(1);
        IText yesText = BuildButtonText(text, hasAnswers ? 0 : null, Base.SystemText.MsgBox_Yes, textFormatter);
        IText noText = BuildButtonText(text, hasAnswers ? 1 : null, Base.SystemText.MsgBox_No, textFormatter);

        var elements = new VerticalStacker(
            new Spacing(0, 5),
            new FixedSizePanel(231, 30, new UiText(body, 231 - 4)),
            new Spacing(0, 5),
            new HorizontalStacker(
                new Spacing(hasAnswers ? 2 : 11, 0), // Two long answers need the room
                new Button(yesText) { DoubleFrame = true }
                    .OnClick(() => OnButton(true)),
                new Spacing(8, 0),
                new Button(noText) { DoubleFrame = true }
                    .OnClick(() => OnButton(false)),
                new Spacing(hasAnswers ? 2 : 10, 0)
            ),
            new Spacing(0, 5)
        );

        var horizontalPad = new HorizontalStacker(
            new Spacing(6, 0),
            elements,
            new Spacing(6, 0)
        );

        AttachChild(new DialogFrame(horizontalPad));
    }

    protected override void Cancel()
    {
        if (!_isMandatory)
            OnButton(false);
    }

    protected override void Respond(int number)
    {
        if (number is 1 or 2)
            OnButton(number == 1);
    }

    public event EventHandler Closed;
    public bool Result { get; private set; }
}