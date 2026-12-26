using System;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Ids;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Combat;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Magic;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui;

public class DialogManager  : ServiceComponent<IDialogManager>, IDialogManager
{
    public record CombatDialogEvent(IReadOnlyBattle Battle) : EventRecord, IVerboseEvent;

    int MaxLayer => Children.OfType<Dialog>().Select(x => (int?)x.Depth).Max() ?? 0;

    public bool HasDialogs => Children.OfType<Dialog>().Any();
    // Those that are seen and wait for something. The windows of a talk are there all the time, and the squares of a fight are behind everything
    public bool IsOnTop(IDialog dialog) => dialog != null && !Children.OfType<ModalDialog>().Any(x => x.IsActive && x.Depth > dialog.Depth);
    public T AddDialog<T>(Func<int, T> constructor) where T : ModalDialog
    {
        ArgumentNullException.ThrowIfNull(constructor);
        return AttachChild(constructor(MaxLayer + 1));
    }

    public DialogManager()
    {
        OnQueryAsync<YesNoPromptEvent, bool>(OnYesNoPrompt);
        OnQueryAsync<ItemQuantityPromptEvent, int>(OnItemQuantityPrompt);
        OnQueryAsync<NumericPromptEvent, int>(OnNumericPrompt);
        OnQueryAsync<TextPromptEvent, string>(OnTextPrompt);
        OnQueryAsync<PartyMemberPromptEvent, PartyMemberId>(OnPartyMemberPrompt);
        OnQueryAsync<ListPromptEvent, int>(OnListPrompt);
        OnQueryAsync<ItemPromptEvent, int>(OnItemPrompt);
        OnQueryAsync<SpellPromptEvent, int>(OnSpellPrompt);
        On<LoadMapPromptEvent>(OnMapNumberPrompt);
        On<ShowCombatPositionsDialogEvent>(_ => AttachChild(new CombatPositionDialog(MaxLayer + 1)));
        On<CombatDialogEvent>(e => AttachChild(new CombatDialog(MaxLayer + 1, e.Battle)));
        On<SessionEndingEvent>(_ => CheckSession());
        OnAsync<WaitForClickEvent>(_ => AttachChild(new InvisibleWaitForClickDialog(MaxLayer + 1)).Task);
        OnAsync<ShowMessageEvent>(e => AttachChild(new TextDialog(e.Text ?? Resolve<ITextFormatter>().Format(e.TextId), default, MaxLayer + 1)).Task);
    }

    // The windows of the previous game disappear with it. Whoever opened them doesn't exist any more, so nobody gets an
    // answer. Every scene has a dialog manager, and those of the other scenes only notice when their scene comes back.
    int _session;
    void CheckSession()
    {
        int session = TryResolve<IGameState>()?.Session ?? 0;
        if (_session == session)
            return;

        _session = session;
        RemoveAllChildren();
    }

    protected override void Subscribed()
    {
        base.Subscribed();
        CheckSession();
    }

    AlbionTask<bool> OnYesNoPrompt(YesNoPromptEvent e)
    {
        var tf = Resolve<ITextFormatter>();
        var source = new AlbionTaskCore<bool>("DialogManager.OnYesNoPrompt");
        var dialog = AttachChild(new YesNoMessageBox(e.Text ?? tf.Format(e.StringId), MaxLayer + 1, tf, e.IsMandatory));
        dialog.Closed += (_, _) => source.SetResult(dialog.Result);
        return source.Task;
    }

    AlbionTask<int> OnItemQuantityPrompt(ItemQuantityPromptEvent e)
    {
        var source = new AlbionTaskCore<int>("DialogManager.OnItemQuantityPrompt");
        var size = Resolve<IAssetManager>().LoadTexture(e.Icon).LogicalSize(e.IconSubId);
        var dialog = AttachChild(new NumericPromptDialog(Resolve<ITextFormatter>().Format(e.Text), 0, e.Max, MaxLayer + 1, 1,
            picture: new UiSpriteElement(e.Icon) { SubId = e.IconSubId }, pictureSize: size, format: e.UseTenths ? x => $"{x / 10}.{x % 10}" : null));
        dialog.Closed += (_, _) => source.SetResult(dialog.Value);
        return source.Task;
    }

    AlbionTask<int> OnNumericPrompt(NumericPromptEvent e)
    {
        var tf = Resolve<ITextFormatter>();
        var source = new AlbionTaskCore<int>("DialogManager.OnNumericPrompt");
        var dialog = AttachChild(new NumericPromptDialog(tf.Format(e.Text), e.Min, e.Max, MaxLayer + 1, e.Start, e.IsMandatory));
        dialog.Closed += (_, _) => source.SetResult(dialog.Value);
        return source.Task;
    }

    AlbionTask<string> OnTextPrompt(TextPromptEvent e)
    {
        var source = new AlbionTaskCore<string>("DialogManager.OnTextPrompt");
        var title = e.Title.IsNone ? null : Resolve<ITextFormatter>().Center().Format(e.Title);
        var dialog = AttachChild(new TextPromptDialog(MaxLayer + 1, title, e.Value));
        dialog.Closed += (_, _) => source.SetResult(dialog.Value);
        return source.Task;
    }

    AlbionTask<PartyMemberId> OnPartyMemberPrompt(PartyMemberPromptEvent e)
    {
        var source = new AlbionTaskCore<PartyMemberId>("DialogManager.OnPartyMemberPrompt");
        var tf = Resolve<ITextFormatter>();
        var party = Resolve<IParty>();
        var members = party.StatusBarOrder.Where(x => e.Members == null || e.Members.Contains(x.Id)).ToArray();
        var dialog = AttachChild(new PartyMemberPromptDialog(tf, MaxLayer + 1, e.Prompt, members, e.IsMandatory, e.Refusals));
        dialog.Closed += (_, _) => source.SetResult(dialog.Result);
        return source.Task;
    }

    AlbionTask<int> OnListPrompt(ListPromptEvent e)
    {
        var source = new AlbionTaskCore<int>("DialogManager.OnListPrompt");
        var dialog = AttachChild(new ListPromptDialog(Resolve<ITextFormatter>(), MaxLayer + 1, e.Prompt, e.Options));
        dialog.Closed += (_, _) => source.SetResult(dialog.Result);
        return source.Task;
    }

    AlbionTask<int> OnItemPrompt(ItemPromptEvent e)
    {
        var source = new AlbionTaskCore<int>("DialogManager.OnItemPrompt");
        var dialog = AttachChild(new ItemPromptDialog(Resolve<ITextFormatter>(), MaxLayer + 1, e.Prompt, e.Options));
        dialog.Closed += (_, _) => source.SetResult(dialog.Result);
        return source.Task;
    }

    AlbionTask<int> OnSpellPrompt(SpellPromptEvent e)
    {
        var source = new AlbionTaskCore<int>("DialogManager.OnSpellPrompt");
        var dialog = AttachChild(new SpellPromptDialog(Resolve<ITextFormatter>(), MaxLayer + 1, e.Choices));
        dialog.Closed += (_, _) => source.SetResult(dialog.Result);
        return source.Task;
    }

    void OnMapNumberPrompt(LoadMapPromptEvent _)
    {
        var dialog = AttachChild(new LoadMapPromptDialog(new LiteralText("Select map"), 100, 399));
        dialog.Closed += (_, _) =>
        {
            if (dialog.Value is { } map)
                Raise(new LoadMapEvent((Base.Map)map)); // TODO: Include mod maps
        };
    }
}