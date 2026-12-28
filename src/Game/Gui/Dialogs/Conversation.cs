using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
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
    readonly HashSet<WordId> _heard = []; // Words of the original that this partner has answered

    ITextFormatter _tf;
    ConversationTextWindow _textWindow;
    ConversationTopicWindow _topicsWindow;
    ConversationOptionsWindow _optionsWindow;
    bool _done;

    public Conversation(PartyMemberId partyMemberId, ICharacterSheet npc)
    {
        On<EndDialogueEvent>(_ => Close());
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
        _topicsWindow = dialogs.AddDialog(depth => new ConversationTopicWindow(depth) { IsActive = false, Understand = Understand });
    }

    /// <summary>
    /// The questions that can always be asked: the profession, if there is an answer to it, and the standard deeds. A text of the
    /// conversation can replace all of them. Then only those are left that are in this text, in its own words (Add_default_MC_entries).
    /// Nobody can be asked to join: whoever wants to come along says so himself. Only somebody who is in the party can be sent away.
    /// </summary>
    (IText, BlockId?, BlockId)[] BuildStandardOptions()
    {
        var replacement = _standardOptions is { } textId ? _tf.Format(textId) : null;
        var present = replacement?.GetBlocks().Select(x => (int)x.BlockId).ToHashSet();
        var options = new List<(IText, BlockId?, BlockId)>();
        void add(int number, Base.SystemText text, BlockId deed)
        {
            if (replacement == null)
                options.Add((_tf.Format(text), null, deed));
            else if (present.Contains(number))
                options.Add((replacement, (BlockId)number, deed));
        }

        if (FindProfessionText() != null)
            add(StandardDeeds.Length, Base.SystemText.Dialog_WhatsYourProfession, BlockId.Profession); // Comes behind the deeds in the text, but first in the window

        add(0, Base.SystemText.Dialog_WhatDoYouKnowAbout, BlockId.QueryWord);
        add(1, Base.SystemText.Dialog_WhatDoYouKnowAboutThisItem, BlockId.QueryItem);
        if (IsPartnerInParty)
            add(3, Base.SystemText.Dialog_IWouldLikeYouToLeaveUs, BlockId.AskToLeave);
        add(4, Base.SystemText.Dialog_ItsBeenNiceTalkingToYou, BlockId.Farewell);
        return options.ToArray();
    }

    /// <summary>The text with the answer to the question for the profession, or null</summary>
    StringId? FindProfessionText()
    {
        if (_npc.EventSetId.IsNone)
            return null;

        var setId = _npc.EventSetId.ToEventText();
        if (Resolve<IModApplier>().LoadAssetCached(setId) is not IStringSet strings)
            return null;

        // Only the first text counts. Others with such a block contain other words for the standard questions
        var id = new StringId(setId, 0);
        return strings.Count > 0 && Tokeniser.Tokenise(strings.GetString(id)).Any(x => x.Token == Token.Block && x.Argument is 0) ? id : null;
    }

    /// <summary>A text with answers to choose from. The number is needed to find the chain for the answer.</summary>
    record Question(StringId TextId, bool HasStandardOptions);

    Question _current; // Asked next, but only once
    Question _default; // Offered whenever there is no current question
    StringId? _standardOptions; // Text with other words for the standard questions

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
                    if (FindProfessionText() is not { } textId)
                        break;

                    var text = _tf.Ink(Base.Ink.Yellow).Format(textId);
                    DiscoverTopics(text.GetBlocks().Where(x => x.BlockId == BlockId.Profession).SelectMany(x => x.Words));
                    _textWindow.Show(text, BlockId.Profession);
                    await _textWindow.Closed();
                    break;
                }

            case BlockId.QueryWord:
                {
                    _topicsWindow.IsActive = true;
                    var words = await _topicsWindow.GetWords(_topics);
                    if (words.Count == 0)
                        break;

                    if (words[0] == ConversationTopicWindow.UnknownWord)
                    {
                        if (!await TriggerAction(ActionType.UnknownWord, 0, AssetId.None))
                            await Say(IsPartnerInParty
                                ? Base.SystemText.Dialog_IDontUnderstandThatTom
                                : Base.SystemText.Dialog_IDontUnderstandThat);
                    }
                    else
                    {
                        var numbers = Resolve<IWordLookup>().GetMeanings(words[0]) is [var own, ..] ? own : null;
                        if (!await AskAboutWords(words) && !await TriggerAction(ActionType.AnyWord, 0, numbers?[^1] ?? words[0]))
                            await Say(IsPartnerInParty
                                ? Base.SystemText.Dialog_ICantTellYouAnythingAboutThisTom
                                : Base.SystemText.Dialog_ICannotSayAnythingAboutThis);
                    }
                    break;
                }

            case BlockId.QueryItem:
                {
                    // One of the things of the talking member
                    var sheet = TryResolve<IGameState>()?.GetSheet(_partyMemberId.ToSheet()) ?? Assets.LoadSheet(_partyMemberId.ToSheet());
                    var prompt = ItemPromptEvent.ForThingsOf(sheet.Inventory, new StringId((TextId)Base.SystemText.Dialog_OfferWhichItem));
                    int choice = await RaiseQueryA(prompt);
                    if (choice < 0)
                        break;

                    var itemId = prompt.Options[choice].Slot.Item;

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
                    // Only a question of the conversation itself can offer this. If nobody has thought of an answer, the other one doesn't want to
                    if (Resolve<IParty>().StatusBarOrder.Count >= SavedGame.MaxPartySize)
                        await Say(Base.SystemText.Dialog_ThePartySeemsToBeComplete);

                    if (!await TriggerAction(ActionType.AskToJoin, 0, AssetId.None))
                        await Say(Base.SystemText.Dialog_ThanksButIThinkIdRatherNotJoinYou);
                    break;
                }

            case BlockId.AskToLeave:
                {
                    // Most of them have something to say about it. Whoever hasn't goes at once
                    if (!await TriggerAction(ActionType.AskToLeave, 0, AssetId.None))
                    {
                        await Say(Base.SystemText.Dialog_AlrightIllLeave);
                        await RaiseA(new RemovePartyMemberEvent(new PartyMemberId(AssetType.PartyMember, _npc.Id.Id), 1, 0));
                        return true;
                    }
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

    // Those who can be met before they join are none of the party yet
    bool IsPartnerInParty => _npc.Id.Type == AssetType.PartySheet && Resolve<IParty>()[new PartyMemberId(AssetType.PartyMember, _npc.Id.Id)] != null;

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

        // The texts belong to the set with the chain. That can also be the one with the common words, or a scene that a chain has begun
        var textSource = Context is EventContext { EventSet: { } set }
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
            case TextLocation.StandardOptions: _standardOptions = mapTextEvent.SubId == NoQuestion ? null : (StringId)textId; return true;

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

    /// <summary>
    /// What somebody typed can be a form of several words in a translation. Those count that this partner has an answer to, the closest ones
    /// first. If he has none to any of them, it's the best one in the dictionary, and he says that he doesn't know it.
    /// </summary>
    List<WordId> Understand(string typed)
    {
        var lookup = Resolve<IWordLookup>();
        var known = lookup.ParseAll(typed)
            .Select(x => x.Where(y => lookup.GetMeanings(y).Any(z => DescribeAnswer(z) != null)).ToList())
            .FirstOrDefault(x => x.Count > 0);

        return known ?? [lookup.Parse(typed)];
    }

    /// <summary>
    /// The original has one meaning for each word and one answer to it. If a translation has the same word for several of them, all the
    /// answers are given one after the other, each of them once. An answer that asks something back or ends the talk comes before the
    /// rest, so what has not been heard yet goes first the next time.
    /// </summary>
    async AlbionTask<bool> AskAboutWords(IReadOnlyList<WordId> words)
    {
        var lookup = Resolve<IWordLookup>();
        var meanings = words.SelectMany(lookup.GetMeanings).DistinctBy(x => x[0]).ToList();
        var answers = new List<IGrouping<string, IReadOnlyList<WordId>>>();
        if (meanings.Count > 1)
        {
            answers = meanings
                .GroupBy(DescribeAnswer)
                .Where(x => x.Key != null)
                .OrderBy(x => x.All(y => _heard.Contains(y[0])))
                .ToList();
        }

        if (answers.Count == 0) // Then there is nothing but an answer to any word
            return meanings.Count > 0 && await AskAboutMeaning(meanings[0]);

        bool triggered = false;
        foreach (var answer in answers)
        {
            if (!await AskAboutMeaning(answer.First()))
                continue;

            triggered = true;
            foreach (var numbers in answer)
                Hear(numbers);

            if (_current != null || _done || !IsSubscribed)
                break;
        }

        return triggered;
    }

    async AlbionTask<bool> AskAboutMeaning(IReadOnlyList<WordId> numbers)
    {
        foreach (var number in numbers)
        {
            if (!await TriggerWordAction(number))
                continue;

            Hear(numbers);
            return true;
        }

        return false;
    }

    // TXT-04: mark the topic of the list, which is the first number of the word, and not the one that owned the chain
    void Hear(IReadOnlyList<WordId> numbers)
    {
        _heard.Add(numbers[0]);
        _topics[numbers[0]] = WordStatus.Discussed;
        foreach (var number in numbers) // A game that began in another language may know the word by another number
            if (_topics.ContainsKey(number))
                _topics[number] = WordStatus.Discussed;
    }

    /// <summary>What the partner does when he hears a word: the same text for two words that lead to the same, null if he has nothing to say to this one</summary>
    string DescribeAnswer(IReadOnlyList<WordId> numbers)
    {
        foreach (var number in numbers)
        {
            foreach (var setId in new[] { _npc.EventSetId, _npc.WordSetId })
            {
                var set = setId.IsNone ? null : Assets.LoadEventSet(setId);
                if (new EventAction(ActionType.Word, 0, number).FindChain(set, ActionRelation.Self) is not { } index)
                    continue;

                if (((ActionEvent)set!.Events[index].Event).Argument.Id != number.Id) // An answer to any word
                    break; // The second set isn't asked any more

                var seen = new Dictionary<IEventNode, int>();
                return $"{setId} {Describe(set.Events[index].Next)}";

                string Describe(IEventNode node)
                {
                    if (node == null)
                        return "";
                    if (!seen.TryAdd(node, seen.Count))
                        return $"#{seen[node]}";
                    return $"{node.Event};{(node is IBranchNode branch ? $"({Describe(branch.NextIfFalse)})" : "")}{Describe(node.Next)}";
                }
            }
        }

        return null;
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
        var exchange = Exchange; // The chain can lead away, and then this is no longer part of anything when it ends
        var words = Resolve<IWordLookup>();
        await Resolve<IEventActionManager>().Perform(action);
        if (action.PartnerReacted)
            exchange.Raise(new EventVisitedEvent(ConversationMemory.GetEntry(_npc.Id, action, words)), this);

        return action.PartnerReacted;
    }
}
