using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Ids;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Holds a conversation by using the real windows: picks an option, enters a word or shows an item, then leaves.</summary>
class ConversationPlayer : Component
{
    static readonly Dictionary<BlockId, TextId> OptionTexts = new()
    {
        [BlockId.QueryWord] = Base.SystemText.Dialog_WhatDoYouKnowAbout,
        [BlockId.QueryItem] = Base.SystemText.Dialog_WhatDoYouKnowAboutThisItem,
        [BlockId.AskToJoin] = Base.SystemText.Dialog_WouldYouLikeToJoinUs,
        [BlockId.AskToLeave] = Base.SystemText.Dialog_IWouldLikeYouToLeaveUs,
        [BlockId.Farewell] = Base.SystemText.Dialog_ItsBeenNiceTalkingToYou,
        [BlockId.Profession] = Base.SystemText.Dialog_WhatsYourProfession,
    };

    // Questions with their own words for the standard options have them in blocks with these numbers
    static readonly List<BlockId> OwnWords = [BlockId.QueryWord, BlockId.QueryItem, BlockId.AskToJoin, BlockId.AskToLeave, BlockId.Farewell];

    readonly BlockId _wanted;
    readonly string _input;
    bool _wasAsked;
    int _times;
    int _answersGiven;

    /// <param name="wanted">The standard option to pick, MainText to just leave</param>
    /// <param name="input">The word to enter, or the name of the item to show</param>
    /// <param name="firstAnswer">Which of its own answers it gives first, the next ones follow in turn</param>
    /// <param name="times">How often it picks the standard option</param>
    public ConversationPlayer(BlockId wanted, string input, int firstAnswer = 0, int times = 1)
    {
        _times = times;
        _answersGiven = firstAnswer;
        _wanted = wanted;
        _input = input;
        _wasAsked = wanted == BlockId.MainText;
    }

    /// <summary>Knows the answer to the present question, for a talk that has to lead somewhere. Null if it doesn't matter</summary>
    public Func<BlockId?> Answer { get; init; }

    /// <summary>What the other one said, without anything but the letters</summary>
    public List<string> Said { get; } = [];
    public static string Letters(string s) => string.Concat(s.Where(char.IsLetter));

    public void Play(HeadlessGame game, Func<bool> isDone)
    {
        for (int i = 0; !isDone(); i++)
        {
            if (i > 500)
                throw new TimeoutException("The conversation doesn't end");
            Step(game);
        }
    }

    static readonly PropertyInfo ChildrenProperty = typeof(Component).GetProperty("Children", BindingFlags.Instance | BindingFlags.NonPublic);
    public static IEnumerable<IComponent> Descendants(IComponent component) =>
        ((IEnumerable<IComponent>)ChildrenProperty.GetValue(component))!
            .Where(x => x.IsSubscribed)
            .SelectMany(x => Descendants(x).Prepend(x));

    static string GetText(ConversationOption option) => string.Concat(option.Text.GetBlocks().Select(x => x.Text));

    internal void Step(HeadlessGame game)
    {
        var dialogs = (Component)Resolve<IDialogManager>();
        List<T> Find<T>() => Descendants(dialogs).OfType<T>().ToList();

        if (Find<TextPromptDialog>().Count > 0)
        {
            foreach (var c in _input.EnumerateRunes())
                Raise(new TextEntryCharEvent(c));
            Raise(new TextEntryCompleteEvent());
            return;
        }

        if (Find<ConversationTopicWindow>().Count > 0)
        {
            Click(Find<Button>()[^1]); // Enter word
            return;
        }

        if (Find<ItemPromptDialog>() is [var things, ..])
        {
            if (_input == null) // Somebody offers a service and wants to know for which thing
            {
                Raise(new RespondEvent(1));
                if (Find<ItemPromptDialog>().Count > 0) // Not for this one, e.g. because it isn't broken
                    Raise(new CloseWindowEvent());
                return;
            }

            int index = things.Options.ToList().FindIndex(x => Letters(game.Assets.LoadStringSafe(game.Assets.LoadItem(x.Slot.Item).Name))
                .Contains(Letters(_input), StringComparison.OrdinalIgnoreCase));
            Assert.True(index >= 0, $"Nobody has {_input}");
            Raise(new RespondEvent(index + 1));
            return;
        }

        var options = Find<ConversationOption>();
        if (options.Count > 0)
        {
            ConversationOption Pick(BlockId id) => options.Find(x => x.BlockId == null
                ? GetText(x) == game.Assets.LoadStringSafe(OptionTexts[id])
                : (int)x.BlockId == OwnWords.IndexOf(id));
            if (Answer?.Invoke() is { } answer && options.Find(x => x.BlockId == answer) is { } known)
            {
                known.Trigger();
                return;
            }

            var option = _wasAsked ? null : Pick(_wanted);
            if (option != null)
                _wasAsked = --_times <= 0;

            // Say goodbye when it's done. Until then, or when that isn't possible, try one answer after the other
            if (option == null && _wasAsked)
                option = Pick(BlockId.Farewell);
            var answers = options.Where(x => x.BlockId is >= (BlockId)10).ToList();
            option ??= answers.Count > 0 ? answers[_answersGiven++ % answers.Count] : Pick(BlockId.Farewell) ?? options[0];
            option.Trigger();
            return;
        }

        if (Descendants(dialogs).Any(x => x.GetType().Name == "YesNoMessageBox"))
        {
            Raise(new RespondEvent(1));
            return;
        }

        Raise(new LayoutEvent());
        Said.AddRange(Find<ConversationTextWindow>().Select(x => Letters(string.Concat(Descendants(x).OfType<UiTextLine>()))));
        Raise(new DismissMessageEvent());
        Raise(new EngineUpdateEvent(1.0f)); // Long texts have to be scrolled
        Raise(new LayoutEvent());
    }

    static void Click(Button button)
    {
        button.Receive(new HoverEvent(), null);
        button.Receive(new UiLeftClickEvent(), null);
        button.Receive(new UiLeftReleaseEvent(), null);
    }
}
