using System;
using System.Collections.Generic;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>
/// Show a dialog for the player to pick a party member.
/// </summary>
class PartyMemberPromptDialog : QuestionDialog
{
    readonly ITextFormatter _textFormatter;
    readonly IReadOnlyList<IPlayer> _members;
    readonly bool _isMandatory;
    readonly IReadOnlyDictionary<PartyMemberId, TextId> _refusals;

    public PartyMemberPromptDialog(ITextFormatter textFormatter, int depth, StringId promptId, IReadOnlyList<IPlayer> members, bool isMandatory = false, IReadOnlyDictionary<PartyMemberId, TextId> refusals = null)
        : base(DialogPositioning.Center, depth)
    {
        (_textFormatter, _members, _isMandatory, _refusals) = (textFormatter, members, isMandatory, refusals);
        On<DismissMessageEvent>(_ => Cancel());
        On<UiRightClickEvent>(e => { Cancel(); e.Propagating = false; });
        On<CloseWindowEvent>(_ => Cancel());

        var text = textFormatter.Format(promptId);
        var prompt = new TextFilter(x => x.BlockId == BlockId.MainText) { Source = text };
        var portraits = new List<IUiElement> { new VariableSpacing(0, 1) };
        bool first = true;
        foreach (var member in members)
        {
            if (!first)
                portraits.Add(new Spacing(2, 0));
            first = false;

            var pic = new UiSpriteElement(member.Effective.PortraitId);
            var button =
                    new Button(pic)
                    {
                        Theme = refusals?.ContainsKey(member.Id) == true ? ButtonTheme.RefusedSlot : ButtonTheme.Default,
                        IsPressed = true,
                        Padding = -1,
                        Margin = 0,
                    }
                    .OnClick(() => Choose(member.Id))
                    .OnHover(() =>
                    {
                        var name = Assets.LoadCharacterName(member.Effective);
                        Raise(new HoverTextEvent(new LiteralText(name)));
                    })
                    .OnBlur(() => Raise(new HoverTextEvent(null))
                )
                ;

            portraits.Add(new NonGreedy(button));
        }
        portraits.Add(new VariableSpacing(0, 1));

        var elements = new VerticalStacker(
            new Spacing(0, 5),
            new HorizontalStacker(
                portraits
            ),
            new Spacing(0, 5),
            new FixedSizePanel(242, 31, new UiText(prompt)),
            new Spacing(0, 5)
        );

        var horizontalPad = new HorizontalStacker(
            new Spacing(6, 0),
            elements,
            new Spacing(6, 0)
        );

        AttachChild(new DialogFrame(horizontalPad));
    }

    void Choose(PartyMemberId id)
    {
        if (_refusals != null && _refusals.TryGetValue(id, out var refusal))
            Raise(new HoverTextEvent(_textFormatter.Format(refusal)));
        else
            OnButton(id);
    }

    protected override void Cancel()
    {
        if (_isMandatory)
            Raise(new HoverTextEvent(_textFormatter.Format(Base.SystemText.PartySelect_SomebodyMUSTLeadTheParty)));
        else
            Close();
    }

    protected override void Respond(int number)
    {
        if (number >= 1 && number <= _members.Count)
            Choose(_members[number - 1].Id);
    }

    void OnButton(PartyMemberId id)
    {
        Result = id;
        Close();
    }

    void Close()
    {
        Raise(new HoverTextEvent(null)); // Reasons why something can't be chosen don't matter any more
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler Closed;
    public PartyMemberId Result { get; private set; }
}