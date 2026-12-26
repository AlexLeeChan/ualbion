using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Text;

public class ConversationManager : GameServiceComponent<IConversationManager>, IConversationManager
{
    public Conversation Conversation { get; private set; }

    public ConversationManager()
    {
        OnAsync<StartDialogueEvent>(StartDialogue);
        OnAsync<StartPartyDialogueEvent>(StartPartyDialogue);
        OnAsync<TextEvent>(OnBaseTextEvent);
        OnAsync<NpcTextEvent>(OnNpcTextEvent);
        OnAsync<PartyMemberTextEvent>(OnPartyMemberTextEvent);
        OnAsync<ActiveMemberTextEvent>(OnActiveMemberTextEvent);
        On<DumpEventSetEvent>(OnDumpEventSet);
        On<SessionEndingEvent>(_ => CheckSession());
        On<UnloadMapEvent>(_ => EndConversation());
    }

    /// <summary>
    /// Whoever leaves the map leaves the talk as well (Do_map_exit). The chain that led away may go on for long, but what is said then,
    /// e.g. by Bradir and Janiis in the town hall, is no longer part of it.
    /// </summary>
    void EndConversation()
    {
        var conversation = Conversation;
        Conversation = null;
        conversation?.Remove();
    }

    public bool HasText => Children.OfType<TextDialog>().Any();
    int _session; // See DialogManager
    void CheckSession()
    {
        int session = TryResolve<IGameState>()?.Session ?? 0;
        if (_session == session)
            return;

        _session = session;
        Conversation = null;
        RemoveAllChildren();
    }

    protected override void Subscribed()
    {
        base.Subscribed();
        CheckSession();
    }

    [Event("dump_eventset", "Diagnostic: log every action chain in an NPC's event set")]
    public class DumpEventSetEvent : Event
    {
        public DumpEventSetEvent(NpcSheetId npcId) => NpcId = npcId;
        [EventPart("npc")] public NpcSheetId NpcId { get; }
    }

    void OnDumpEventSet(DumpEventSetEvent e)
    {
        var npc = Assets.LoadSheet(e.NpcId);
        if (npc == null) { Warn($"[DumpEventSet] no sheet for {e.NpcId}"); return; }
        foreach (var setId in new[] { npc.EventSetId, npc.WordSetId })
        {
            if (setId.IsNone) continue;
            var set = Assets.LoadEventSet(setId);
            if (set == null) { Warn($"[DumpEventSet] {setId} failed to load"); continue; }
            Info($"[DumpEventSet] {setId}: {set.Chains.Count} chains, {set.Events.Count} events");
            foreach (var chainStart in set.Chains)
            {
                var evt = set.Events[chainStart].Event;
                if (evt is ActionEvent action)
                    Info($"  chain@{chainStart}: Action {action.ActionType} block={action.Block} arg={action.Argument}");
                else
                    Info($"  chain@{chainStart}: {evt?.GetType().Name}");
            }

            for (int i = 0; i < set.Events.Count; i++)
                if (set.Events[i].Event is PlaceActionEvent pa)
                    Info($"  event@{i}: PlaceAction {pa}");
        }
    }

    StringSetId ContextTextSource =>
        Context is EventContext { EventSet: { } } context
            ? context.EventSet.StringSetId
            : Resolve<IMapManager>().Current.MapId.ToMapText();

    AlbionTask OnNpcTextEvent(NpcTextEvent e)
    {
        var textEvent = new TextEvent(e.TextId, TextLocation.PortraitLeft2, e.NpcId);
        return OnBaseTextEvent(textEvent);
    }

    AlbionTask OnPartyMemberTextEvent(PartyMemberTextEvent e)
    {
        var textEvent = new TextEvent(e.TextId, TextLocation.PortraitLeft, e.MemberId.ToSheet());
        return OnBaseTextEvent(textEvent);
    }

    AlbionTask OnActiveMemberTextEvent(ActiveMemberTextEvent e)
        => OnBaseTextEvent(new TextEvent((ushort)e.TextId, TextLocation.PortraitLeft3, SheetId.None));

    // Party members only speak while they are in the party and awake.
    IPlayer GetSpeaker(TextEvent e)
    {
        var party = Resolve<IParty>();
        var speaker = e.Location == TextLocation.PortraitLeft3
            ? party.Leader
            : party[new PartyMemberId(AssetType.PartyMember, e.Speaker.Id)];

        return speaker != null && PlayerConditionMasks.CanAct(Resolve<IGameState>().GetSheet(speaker.Id.ToSheet())) ? speaker : null;
    }

    /// <summary>
    /// Above whatever is open. When somebody of the party puts in a word during a talk, the text of the talk stays where it is, and the remark comes over it
    /// (Text_event, Display_text_in_dialogue). On the lowest layer it was behind the windows of the talk, and those got all the clicks
    /// </summary>
    TextDialog Open(IText text, SpriteId portraitId = default) =>
        TryResolve<IDialogManager>() is { HasDialogs: true } dialogs
            ? dialogs.AddDialog(depth => new TextDialog(text, portraitId, depth))
            : AttachChild(new TextDialog(text, portraitId));

    async AlbionTask OnBaseTextEvent(TextEvent mapTextEvent)
    {
        // Check for custom handling in the current conversation context, if any
        if (Conversation != null && await Conversation.OnText(mapTextEvent))
            return;

        // Default handling

        var tf = Resolve<ITextFormatter>();
        switch (mapTextEvent.Location)
        {
            case TextLocation.NoPortrait:
            case TextLocation.Visible:
                {
                    await Open(tf.Format(mapTextEvent.ToId(ContextTextSource))).Task;
                    return;
                }

            case TextLocation.PortraitLeft:
            case TextLocation.PortraitLeft2:
            case TextLocation.PortraitLeft3:
                {
                    var speakerId = mapTextEvent.Speaker;
                    if (mapTextEvent.Location == TextLocation.PortraitLeft3 || speakerId.Type == AssetType.PartySheet)
                    {
                        var speaker = GetSpeaker(mapTextEvent);
                        if (speaker == null)
                            return;
                        speakerId = speaker.Id.ToSheet();
                    }

                    var portraitId = GetPortrait(speakerId);
                    var text = tf.Ink(Base.Ink.Yellow).Format(mapTextEvent.ToId(ContextTextSource));
                    await Open(text, portraitId).Task;
                    return;
                }

            case TextLocation.QuickInfo:
                await RaiseA(new DescriptionTextEvent(tf.Format(mapTextEvent.ToId(ContextTextSource))));
                return;

            case TextLocation.Conversation:
            case TextLocation.ConversationQuery:
            case TextLocation.ConversationOptions:
            case TextLocation.StandardOptions:
                break; // Handled by Conversation

            default:
                await RaiseA(new DescriptionTextEvent(tf.Format(mapTextEvent.ToId(ContextTextSource)))); // TODO:
                return;
        }
    }

    SpriteId GetPortrait(SheetId id)
    {
        if (id.IsNone)
            return Base.Portrait.GibtEsNicht;

        var sheet = Resolve<IGameState>().GetSheet(id);
        if (sheet is { PortraitId: { IsNone: false } })
            return sheet.PortraitId;
        var leader = Resolve<IParty>().Leader.Effective;
        return leader.PortraitId;
    }

    AlbionTask StartDialogueCommon(PartyMemberId left, CharacterSheet right)
    {
        if (Conversation != null) // Don't allow nested conversations (e.g. a ChaseParty NPC initiating contact-talk while another dialogue is open) - they stack input modes and wedge the UI.
        {
            Info($"Ignoring start_dialogue for {right.Id}: a conversation is already active");
            return AlbionTask.CompletedTask;
        }

        // Language barrier (SYSTEXTS 540): the leader must share a language with the NPC or
        // the talk is refused. Story scripts grant Iskai via ChangeLanguageEvent during the
        // Hunter-Clan recovery, so the organic path is never blocked — this gates going off
        // the path (e.g. straight to an Iskai without the recovery beat). Sheets with NO
        // language flags (special/story NPCs like the mute Mellthas) stay talkable — their
        // event sets handle their own presentation, and blocking them would break recruits.
        var leaderSheet = TryResolve<IGameState>()?.GetSheet(left.ToSheet());
        if (leaderSheet != null
            && right.Languages != 0
            && (leaderSheet.Languages & right.Languages) == 0)
        {
            var tf = TryResolve<ITextFormatter>();
            if (tf != null)
                Raise(new DescriptionTextEvent(tf.Format(Base.SystemText.MapPopup_ThisPersonSpeaksALanguageLeaderDoesntUnderstand)));
            Info($"Refusing dialogue with {right.Id}: no shared language (leader {leaderSheet.Languages}, npc {right.Languages})");
            return AlbionTask.CompletedTask;
        }

        return WithFrozenClock((this, left, right), async static tuple =>
        {
            var (x, left, right) = tuple;
            var conversation = x.AttachChild(new Conversation(left, right));
            x.Conversation = conversation;
            await conversation.Run();
            if (x.Conversation == conversation)
                x.EndConversation();
        });
    }

    // Events can give people something new to talk about, so don't use the sheet they had at the start of the game.
    CharacterSheet GetCurrentSheet(SheetId id) => TryResolve<IGameState>()?.GetSheet(id) as CharacterSheet ?? Assets.LoadSheet(id);

    async AlbionTask StartDialogue(StartDialogueEvent e)
    {
        var party = Resolve<IParty>();
        var npc = GetCurrentSheet(e.NpcId);
        if (npc == null)
        {
            ApiUtil.Assert($"Could not load NPC {e.NpcId}");
            return;
        }

        await StartDialogueCommon(party?.Leader.Id ?? Base.PartyMember.Tom, npc);
    }

    async AlbionTask StartPartyDialogue(StartPartyDialogueEvent e)
    {
        // #67: talking to a party member is only allowed from the world scenes - not the inventory,
        // main menu, combat or 3D map view (where the status-bar portraits are still clickable).
        var sceneId = TryResolve<UAlbion.Game.State.ISceneManager>()?.ActiveSceneId;
        if (sceneId is not (UAlbion.Game.Scenes.SceneId.World2D or UAlbion.Game.Scenes.SceneId.World3D))
            return;

        var sheet = GetCurrentSheet(e.MemberId.ToSheet());
        if (sheet == null)
        {
            Error($"Could not load party member info for \"{e.MemberId}\"");
            return;
        }

        // Tom does the talking in his party. If he can't, there is no conversation
        var party = Resolve<IParty>();
        if (party.Leader.Id != Base.PartyMember.Tom)
        {
            Raise(new SetPartyLeaderEvent(Base.PartyMember.Tom, 3, 0));
            if (party.Leader.Id != Base.PartyMember.Tom)
                return;
        }

        await StartDialogueCommon(Base.PartyMember.Tom, sheet);
    }
}
