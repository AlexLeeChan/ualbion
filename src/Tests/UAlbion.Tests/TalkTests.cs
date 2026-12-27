using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The questions one can ask (Add_FAQ_MC_entries, Add_default_MC_entries), and what happens without an answer</summary>
[Collection(GameDataCollection.Name)]
public class TalkTests
{
    static readonly TextId Word = Base.SystemText.Dialog_WhatDoYouKnowAbout, Item = Base.SystemText.Dialog_WhatDoYouKnowAboutThisItem, Join = Base.SystemText.Dialog_WouldYouLikeToJoinUs,
        Leave = Base.SystemText.Dialog_IWouldLikeYouToLeaveUs, Farewell = Base.SystemText.Dialog_ItsBeenNiceTalkingToYou, Profession = Base.SystemText.Dialog_WhatsYourProfession;

    static HeadlessGame NewGame(params string[] members)
    {
        var game = new HeadlessGame();
        game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20));
        foreach (var member in members)
            game.Do("add_party_member PartyMember." + member);
        return game;
    }

    static string Read(HeadlessGame game, TextId id) => ConversationPlayer.Letters(string.Concat(game.Exchange.Resolve<ITextFormatter>().Format(id).GetBlocks().Select(x => x.Text)));

    /// <summary>What can be asked first. The numbers are those of the parts of a text, null for the usual words</summary>
    static List<(BlockId? Block, string Text)> GetQuestions(HeadlessGame game, SheetId partner)
    {
        ((CharacterSheet)game.State.GetSheet(Base.PartySheet.Tom)).Languages |= game.Assets.LoadSheet(partner).Languages;
        var task = game.Exchange.RaiseA(partner.Type == AssetType.PartySheet
            ? new StartPartyDialogueEvent(new PartyMemberId(AssetType.PartyMember, partner.Id))
            : new StartDialogueEvent((AssetId)partner), null);

        List<ConversationOption> Find() => ConversationPlayer.Descendants((Component)game.Exchange.Resolve<UAlbion.Game.Gui.IDialogManager>()).OfType<ConversationOption>().ToList();
        for (int i = 0; i < 50 && Find().Count == 0; i++)
        {
            game.Exchange.Raise(new DismissMessageEvent(), null);
            game.Exchange.Raise(new EngineUpdateEvent(1.0f), null);
            game.Exchange.Raise(new LayoutEvent(), null);
        }

        var result = Find().Select(x => (x.BlockId, ConversationPlayer.Letters(string.Concat(x.Text.GetBlocks().Where(b => x.BlockId == null || b.BlockId == x.BlockId).Select(b => b.Text))))).ToList();
        game.Exchange.Raise(new EndDialogueEvent(), null);
        game.Finish(() => task.IsCompleted, "talking to " + partner);
        return result;
    }

    [GameDataFact]
    public void StandardQuestionsTest()
    {
        var game = NewGame();
        var questions = GetQuestions(game, Base.NpcSheet.Riko).Where(x => x.Block == null).Select(x => x.Text).ToList();
        Assert.Contains(Read(game, Word), questions);
        Assert.Contains(Read(game, Item), questions);
        Assert.Contains(Read(game, Farewell), questions);
        Assert.DoesNotContain(Read(game, Leave), questions); // He isn't in the party

        // Even those who would join aren't asked, they offer it themselves
        foreach (var npc in new[] { "Riko", "Konny" })
        {
            var id = AssetMapping.Global.EnumerateAssetsOfType(AssetType.NpcSheet).First(x => x.ToString() == "NpcSheet." + npc);
            Assert.DoesNotContain(GetQuestions(NewGame(), id), x => x.Text == Read(game, Join));
        }
    }

    [GameDataFact]
    public void ReplacedQuestionsTest()
    {
        // The crew knows Tom, and is asked in other words: what do you know about, look at this, see you soon, what are you doing
        var game = NewGame();
        var questions = GetQuestions(game, Base.NpcSheet.Christine);
        var own = questions.Where(x => x.Block is >= 0 and <= (BlockId)9).Select(x => (int)x.Block).ToList();
        Assert.Equal([0, 1, 4], own.Where(x => x != 5));
        Assert.DoesNotContain(questions, x => x.Text == Read(game, Farewell) || x.Text == Read(game, Word));
        Assert.All(questions.Where(x => x.Block != null), x => Assert.NotEqual("", x.Text));

        // Drirr can't be sent away before the story allows it
        game = NewGame("Drirr");
        Assert.DoesNotContain(GetQuestions(game, Base.PartySheet.Drirr), x => x.Block == (BlockId)3 || x.Text == Read(game, Leave));
        game.Do("switch Set Switch.Switch599");
        Assert.DoesNotContain(GetQuestions(game, Base.PartySheet.Drirr), x => x.Block == (BlockId)3);
        game.Do("switch Set Switch.Switch77");
        Assert.Contains(GetQuestions(game, Base.PartySheet.Drirr), x => x.Block == (BlockId)3);
    }

    [GameDataFact]
    public void ProfessionIsOnlyOfferedWithAnAnswerTest()
    {
        var game = NewGame();
        int with = 0, without = 0;
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.NpcSheet).Take(60).ToList())
        {
            if (game.Assets.LoadSheet(id) is not { } sheet || sheet.EventSetId.IsNone && sheet.WordSetId.IsNone)
                continue;

            bool hasAnswer = !sheet.EventSetId.IsNone && game.Assets.LoadStringSafe(new StringId(sheet.EventSetId.ToEventText(), 0)).Contains("{BLOK000}", StringComparison.Ordinal);
            var questions = GetQuestions(NewGame(), id);
            if (questions.Count == 0 || questions.All(x => x.Block != null)) // A conversation of its own
                continue;

            Assert.Equal((id, hasAnswer), (id, questions.Any(x => x.Text == Read(game, Profession))));
            if (hasAnswer) with++; else without++;
        }

        Assert.True(with > 3 && without > 0, $"{with} with an answer, {without} without");
    }

    /// <summary>The answer brings new words to ask about: only with hers does Ferina offer to train somebody</summary>
    [GameDataFact]
    public void AProfessionBringsNewWordsTest()
    {
        var game = NewGame();
        SheetId ferina = Base.NpcSheet.Ferina;
        ((CharacterSheet)game.State.GetSheet(Base.PartySheet.Tom)).Languages |= game.Assets.LoadSheet(ferina).Languages;
        void Talk(BlockId question, string word)
        {
            var player = new ConversationPlayer(question, word);
            game.Exchange.Attach(player);
            var task = game.Exchange.RaiseA(new StartDialogueEvent((AssetId)ferina), null);
            player.Play(game, () => task.IsCompleted);
            player.Remove();
        }

        WordId warrior = Base.Word.AWarrior;
        SwitchId asked = Base.Switch.AskedFerinaAboutTraining;
        Talk(BlockId.MainText, null);
        Assert.DoesNotContain(warrior, game.State.DiscoveredWords);
        Talk(BlockId.Profession, null);
        Assert.Contains(warrior, game.State.DiscoveredWords);
        Assert.False(game.State.GetSwitch(asked));
        Talk(BlockId.QueryWord, game.Assets.LoadStringSafe(warrior));
        Assert.True(game.State.GetSwitch(asked));
    }

    [GameDataFact]
    public void TomTalksForThePartyTest()
    {
        var game = NewGame("Drirr", "Sira");
        game.Do("set_party_leader PartyMember.Sira 3 0");
        Assert.Equal((PartyMemberId)Base.PartyMember.Sira, game.Party.Leader.Id);
        GetQuestions(game, Base.PartySheet.Drirr);
        Assert.Equal((PartyMemberId)Base.PartyMember.Tom, game.Party.Leader.Id);
    }

    [GameDataFact]
    public void SomethingIsOfferedTest()
    {
        var game = NewGame();
        game.Do("change_item PartyMember.Tom Item.Torch AddAmount 1");
        var seen = new List<string>();
        game.Exchange.Attach(new PromptListener(e => seen.Add(e.Prompt.ToString())));
        var name = game.Assets.LoadStringSafe(game.Assets.LoadItem(Base.Item.Torch).Name);
        var said = EventCoverageTests.Talk(game, Base.NpcSheet.Riko, BlockId.QueryItem, name);
        Assert.Equal([new StringId((TextId)Base.SystemText.Dialog_OfferWhichItem).ToString()], seen);
        Assert.Contains(said, x => x.Contains(Read(game, Base.SystemText.Dialog_ICantTellYouAnythingAboutThisTom), StringComparison.Ordinal)
            || x.Contains(Read(game, Base.SystemText.Dialog_ImNotInterestedInThisItem), StringComparison.Ordinal));
        Assert.Equal(1, game.Party.GetItemCount(Base.Item.Torch));
    }

    class PromptListener : Component { public PromptListener(Action<ItemPromptEvent> action) => On(action); }
}
