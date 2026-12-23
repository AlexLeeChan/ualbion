using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Transitions;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

public class Conversation : GameComponent
{
    const int NoQuestion = 0xff;
    const int FirstAnswerId = 10; // The blocks below that are answers to the standard questions

    // A question without the standard options can still offer some of them, worded by itself. It does so by having
    // blocks with these numbers, which belong to the data and have nothing to do with the values of BlockId.
    static readonly BlockId[] StandardDeeds =
    [
        BlockId.QueryWord,
        BlockId.QueryItem,
        BlockId.AskToJoin,
        BlockId.AskToLeave,
        BlockId.Farewell
    ];

    static readonly Vector2 ConversationPositionLeft = new(20, 20); // For 'give item' transitions
    static readonly Vector2 ConversationPositionRight = new(335, 20);

    readonly PartyMemberId _partyMemberId;
    readonly ICharacterSheet _npc;
    readonly Dictionary<WordId, WordStatus> _topics = [];

    ITextFormatter _tf;
    ConversationTextWindow _textWindow;
    ConversationTopicWindow _topicsWindow;
    ConversationOptionsWindow _optionsWindow;
    ConversationItemWindow _itemWindow;
    bool _done;

    public Conversation(PartyMemberId partyMemberId, ICharacterSheet npc)
    {
        On<EndDialogueEvent>(_ => Close());
        On<UnloadMapEvent>(_ => Close());
        On<DataChangeEvent>(OnDataChange);

        _partyMemberId = partyMemberId;
        _npc = npc ?? throw new ArgumentNullException(nameof(npc));
    }

    public ICharacterSheet Partner => _npc;
    void Close() => _done = true;

    protected override void Subscribed()
    {
        Raise(new PushInputModeEvent(InputMode.Conversation));

        _tf = Resolve<ITextFormatter>();
        var game = TryResolve<IGameState>();
        var dialogs = Resolve<IDialogManager>();
        var sheet = game?.GetSheet(_partyMemberId.ToSheet()) ?? Assets.LoadSheet(_partyMemberId.ToSheet());

        // Seed this conversation's topic list with every keyword the party has already
        // discovered (from any NPC) so words carry across the whole roster, not just within
        // one chat. New words found here are shared back via DiscoverTopics → DiscoverWord.
        if (game != null)
            foreach (var word in game.DiscoveredWords)
                _topics.TryAdd(word, WordStatus.Mentioned);

        AttachChild(new ConversationParticipantLabel(sheet, false));
        AttachChild(new ConversationParticipantLabel(_npc, true));

        _textWindow = dialogs.AddDialog(depth => new ConversationTextWindow(depth));
        _optionsWindow = dialogs.AddDialog(depth => new ConversationOptionsWindow(depth) { IsActive = false });
        _topicsWindow = dialogs.AddDialog(depth => new ConversationTopicWindow(depth) { IsActive = false });
        _itemWindow = dialogs.AddDialog(depth => new ConversationItemWindow(depth) { IsActive = false });
    }

    (IText, BlockId?, BlockId)[] BuildStandardOptions()
    {
        var options = new List<(IText, BlockId?, BlockId)>
        {
            (_tf.Format(Base.SystemText.Dialog_WhatDoYouKnowAbout), null, BlockId.QueryWord),
            (_tf.Format(Base.SystemText.Dialog_WhatDoYouKnowAboutThisItem), null, BlockId.QueryItem),
        };

        // DLG-02: "What's your profession?" reads the NPC's event-text set; a word-set-only NPC
        // (EventSetId.IsNone) has none, so only offer it when an event set exists.
        if (!_npc.EventSetId.IsNone)
            options.Insert(0, (_tf.Format(Base.SystemText.Dialog_WhatsYourProfession), null, BlockId.Profession));

        // Recruitment / dismissal are offered only when the NPC's set actually has the chain
        // (ActionType 0x4 / 0x5). The chain bodies do the real add/remove_party_member.
        if (HasAction(ActionType.AskToJoin))
            options.Add((_tf.Format(Base.SystemText.Dialog_WouldYouLikeToJoinUs), null, BlockId.AskToJoin));
        if (HasAction(ActionType.AskToLeave))
            options.Add((_tf.Format(Base.SystemText.Dialog_IWouldLikeYouToLeaveUs), null, BlockId.AskToLeave));

        options.Add((_tf.Format(Base.SystemText.Dialog_ItsBeenNiceTalkingToYou), null, BlockId.Farewell));
        return options.ToArray();
    }

    // True when the conversing NPC's event set (or word set) has a chain headed by this
    // action type with the default block/argument (AskToJoin/AskToLeave carry neither).
    bool HasAction(ActionType type)
    {
        if (!_npc.EventSetId.IsNone && Assets.LoadEventSet(_npc.EventSetId) is { } set
            && new EventAction(type).FindChain(set, ActionRelation.Self) != null)
            return true;
        if (!_npc.WordSetId.IsNone && Assets.LoadEventSet(_npc.WordSetId) is { } wordSet
            && new EventAction(type).FindChain(wordSet, ActionRelation.Self) != null)
            return true;
        return false;
    }

    /// <summary>A text with answers to choose from. The number is needed to find the chain for the answer.</summary>
    record Question(StringId TextId, bool HasStandardOptions);

    Question _current; // Asked next, but only once
    Question _default; // Offered whenever there is no current question

    public async AlbionTask Run()
    {
        if (!await TriggerAction(ActionType.StartDialogue, 0, AssetId.None) && !_done)
            await Say(IsPartnerInParty ? Base.SystemText.Dialog_HiTomWhatsUp : Base.SystemText.Dialog_Greetings);

        while (!_done && IsSubscribed)
        {
            var question = _current ?? _default;
            bool isNew = _current != null;
            _current = null;

            (IText, BlockId?, BlockId)[] answers = null;
            if (question != null)
            {
                var text = _tf.Ink(Base.Ink.Yellow).Format(question.TextId);
                DiscoverTopics(text.GetBlocks().SelectMany(x => x.Words));

                // Only the part that the other one says. The answers are shown in the window for the options.
                _textWindow.Show(text, BlockId.MainText);
                if (isNew)
                    await _textWindow.Closed();

                var blocks = text.GetBlocks().Select(x => x.BlockId).Distinct().ToList();
                var chosen = blocks.Where(x => (int)x >= FirstAnswerId).Select(x => (text, (BlockId?)x, x));
                if (!question.HasStandardOptions)
                {
                    chosen = chosen.Concat(blocks
                        .Where(x => (int)x >= 0 && (int)x < StandardDeeds.Length)
                        .Select(x => (text, (BlockId?)x, StandardDeeds[(int)x])));
                }

                answers = chosen.ToArray();
            }

            if (_done || !IsSubscribed)
                return;

            var standardOptions = question is { HasStandardOptions: false } && answers.Length > 0 ? null : BuildStandardOptions();
            var blockId = await _optionsWindow.GetOption(answers, standardOptions);
            if (await BlockClicked(blockId, question?.TextId.SubId ?? 0))
                return;
        }
    }

    async AlbionTask<bool> BlockClicked(BlockId blockId, ushort promptNumber = 0) // return true if conversation is complete
    {
        switch (blockId)
        {
            case BlockId.Profession:
                {
                    var setId = _npc.EventSetId.ToEventText();
                    var strings = (IStringSet)Resolve<IModApplier>().LoadAssetCached(setId);
                    if (strings == null) // DLG-02: defensive — no event-text set for this NPC
                        break;

                    ushort subId = 0;
                    for (ushort i = 0; i < strings.Count; i++)
                    {
                        var s = strings.GetString(new StringId(setId, i));
                        if (Tokeniser.Tokenise(s).Any(x => x.Token == Token.Block && x.Argument is 0))
                        {
                            subId = i;
                            break;
                        }
                    }

                    var text = _tf.Ink(Base.Ink.Yellow).Format(new StringId(setId, subId));
                    _textWindow.Show(text, BlockId.Profession);
                    await _textWindow.Closed();
                    break;
                }

            case BlockId.QueryWord:
                {
                    _topicsWindow.IsActive = true;
                    var wordId = await _topicsWindow.GetWord(_topics);

                    if (wordId == ConversationTopicWindow.UnknownWord)
                    {
                        if (!await TriggerAction(ActionType.UnknownWord, 0, AssetId.None))
                            await Say(IsPartnerInParty
                                ? Base.SystemText.Dialog_IDontUnderstandThatTom
                                : Base.SystemText.Dialog_IDontUnderstandThat);
                    }
                    else if (!wordId.IsNone)
                    {
                        var lookup = Resolve<IWordLookup>();
                        bool triggered = false;
                        var last = wordId;
                        foreach (var homonym in lookup.GetHomonyms(wordId))
                        {
                            last = homonym;
                            if (await TriggerWordAction(homonym)) { triggered = true; break; }
                        }
                        // TXT-04: mark the CLICKED topic (its _topics key is wordId, the first
                        // homonym from WordLookup.Parse) as discussed — not the homonym that owned
                        // the chain, which may be a different id and leave the clicked row Mentioned.
                        if (triggered)
                            _topics[wordId] = WordStatus.Discussed;
                        else if (!await TriggerAction(ActionType.AnyWord, 0, last))
                            await Say(IsPartnerInParty
                                ? Base.SystemText.Dialog_ICantTellYouAnythingAboutThisTom
                                : Base.SystemText.Dialog_ICannotSayAnythingAboutThis);
                    }
                    break;
                }

            case BlockId.QueryItem:
                {
                    // "What do you know about this item?" — pick an item from the talking
                    // member's inventory, then fire the NPC's AskAboutItem action chain.
                    // Without a matching chain the NPC gives the standard brush-off.
                    var game = TryResolve<IGameState>();
                    var sheet = game?.GetSheet(_partyMemberId.ToSheet()) ?? Assets.LoadSheet(_partyMemberId.ToSheet());

                    var seen = new HashSet<ItemId>();
                    var items = new List<(ItemId, IText)>();
                    foreach (var slot in sheet.Inventory.EnumerateAll())
                    {
                        if (slot.Item.IsNone || slot.Item.Type != AssetType.Item || !seen.Add(slot.Item))
                            continue;
                        var item = Assets.LoadItem(slot.Item);
                        if (item == null)
                            continue;
                        items.Add((slot.Item, _tf.NoWrap().Format(item.Name)));
                    }

                    _itemWindow.IsActive = true;
                    var itemId = await _itemWindow.GetItem(items);
                    if (itemId.IsNone)
                        break;

                    // The item is only handed over when a chain asks for it with the execute event.
                    var pickedItem = Assets.LoadItem(itemId);
                    var action = new EventAction(ActionType.AskAboutItem, (byte)(pickedItem?.TypeId ?? 0), itemId)
                    {
                        Actor = ActionActor.PartyMember,
                        ActorId = _partyMemberId,
                        IsForbidden = true,
                        Deed = () =>
                        {
                            Raise(new ChangeItemEvent((TargetId)_partyMemberId, itemId, NumericOperation.SubtractAmount, 1));
                            return AlbionTask.FromResult(true);
                        }
                    };

                    if (!await TriggerAction(action))
                        await Say(Base.SystemText.Dialog_ImNotInterestedInThisItem);
                    break;
                }

            case BlockId.AskToJoin:
                {
                    // The AskToJoin chain runs the prompt + add_party_member (and shows the
                    // "party complete" / recruit-response text itself). Only offered when the
                    // chain exists, so a false return here is unexpected — log via the default.
                    if (!await TriggerAction(ActionType.AskToJoin, 0, AssetId.None))
                        Warn("Conversation: AskToJoin offered but no chain ran");
                    break;
                }

            case BlockId.AskToLeave:
                {
                    // The AskToLeave chain runs the prompt + remove_party_member (which clears
                    // the member's home-NPC RemovedNpcs bit — see Party.OnRemovePartyMember).
                    if (!await TriggerAction(ActionType.AskToLeave, 0, AssetId.None))
                        Warn("Conversation: AskToLeave offered but no chain ran");
                    break;
                }

            case BlockId.Farewell:
                {
                    if (await TriggerAction(ActionType.FinishDialogue, 0, AssetId.None))
                        return true; // If there was a custom finish-dialogue script then we don't need to show the default message

                    await Say(IsPartnerInParty ? Base.SystemText.Dialog_SeeYouTom : Base.SystemText.Dialog_Farewell);
                    return true;
                }

            default:
                {
                    // Numbered conversation options (regular block ids start at 10) dispatch a
                    // DialogueLine action keyed by (block, prompt-number). The prompt number is
                    // the SubId of the text event that presented the options — RE'd shape:
                    // `action DialogueLine <block> PromptNumber.<subId>` (AlbionDecompilerTests).
                    // These chains carry the branching dialogue, recruitment (add_party_member
                    // behind a prompt_player), quest beats, etc. — the bulk of conversation flow.
                    if ((int)blockId >= FirstAnswerId)
                    {
                        var promptArg = new AssetId(AssetType.PromptNumber, promptNumber);
                        if (!await TriggerAction(ActionType.DialogueLine, (byte)blockId, promptArg))
                            Warn($"Conversation: no DialogueLine chain for block {(int)blockId} prompt {promptNumber}");
                        break;
                    }

                    // MainText (-1) is a UiText filtering pseudo-id never dispatched here.
                    // Anything else is malformed data.
                    Warn($"Conversation: unhandled block id {blockId}");
                    break;
                }
        }

        return false;
    }

    bool IsPartnerInParty => _npc.Id.Type == AssetType.PartySheet;

    async AlbionTask Say(TextId textId)
    {
        _textWindow.Show(_tf.Ink(Base.Ink.Yellow).Format(textId), BlockId.MainText);
        await _textWindow.Closed();
    }

    protected override void Unsubscribed()
    {
        _textWindow.Remove();
        _topicsWindow.Remove();
        _optionsWindow.Remove();

        _textWindow = null;
        _topicsWindow = null;
        _optionsWindow = null;

        Raise(new PopInputModeEvent());
    }

    void DiscoverTopics(IEnumerable<WordId> topics)
    {
        var state = TryResolve<IGameState>();
        foreach (var topic in topics)
        {
            if (!_topics.TryGetValue(topic, out var currentStatus) || currentStatus == WordStatus.Unknown)
                _topics[topic] = WordStatus.Mentioned;
            // Share the discovery across NPCs so the word stays askable elsewhere.
            state?.DiscoverWord(topic);
        }
    }

    /// <summary>Show a text as part of the conversation. Returns false if the text needs a window of its own.</summary>
    public async AlbionTask<bool> OnText(TextEvent mapTextEvent)
    {
        ArgumentNullException.ThrowIfNull(mapTextEvent);

        // The texts belong to the set with the chain, which can also be the one with the common words
        var textSource = Context is EventContext { EventSet: { } set } && set.Id.Type == AssetType.EventSet
            ? set.StringSetId
            : (StringSetId)_npc.EventSetId.ToEventText();

        var textId = mapTextEvent.ToId(textSource);
        switch (mapTextEvent.Location)
        {
            case TextLocation.NoPortrait:
                {
                    var text = _tf.Ink(Base.Ink.Yellow).Format(textId);
                    DiscoverTopics(text.GetBlocks().SelectMany(x => x.Words));
                    _textWindow.Show(text, null);
                    await _textWindow.Closed();
                    return true;
                }

            // The question is asked when the chain has ended, see Run
            case TextLocation.Conversation: _current = new Question(textId, true); return true;
            case TextLocation.ConversationQuery: _current = new Question(textId, false); return true;
            case TextLocation.ConversationOptions: _default = mapTextEvent.SubId == NoQuestion ? null : new Question(textId, true); return true;
            case TextLocation.DefaultQuery: _default = mapTextEvent.SubId == NoQuestion ? null : new Question(textId, false); return true;
            case TextLocation.StandardOptions: return true; // Texts that replace the standard questions aren't supported

            default:
                return false;
        }

    }

    void OnDataChange(IDataChangeEvent e) // Handle item transitions when the party receives items
    {
        if (e is not ChangeItemEvent { Operation: NumericOperation.AddAmount } cie)
            return;

        var transitionEvent = new LinearItemTransitionEvent(cie.ItemId,
            (int)ConversationPositionRight.X,
            (int)ConversationPositionRight.Y,
            (int)ConversationPositionLeft.X,
            (int)ConversationPositionLeft.Y,
            null);
        Raise(transitionEvent);
    }

    async AlbionTask<bool> TriggerWordAction(WordId wordId)
    {
        // TXT-04: the "Discussed" mark is applied by the caller against the CLICKED topic key, not
        // here against the (possibly different) homonym that owned the chain.
        return await TriggerAction(ActionType.Word, 0, wordId);
    }

    AlbionTask<bool> TriggerAction(ActionType type, byte block, AssetId argument)
        => TriggerAction(new EventAction(type, block, argument) { Actor = ActionActor.PartyMember, ActorId = _partyMemberId });

    async AlbionTask<bool> TriggerAction(EventAction action) // Return true if the other person reacted
    {
        await Resolve<IEventActionManager>().Perform(action);
        if (action.PartnerReacted)
            Raise(new EventVisitedEvent(ConversationMemory.GetEntry(_npc.Id, action, Resolve<IWordLookup>())));

        return action.PartnerReacted;
    }
}
