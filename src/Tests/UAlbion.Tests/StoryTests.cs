using System;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Plays pieces of the original scripts.</summary>
[Collection(GameDataCollection.Name)]
public class StoryTests
{
    static HeadlessGame NewGame(Base.Map map)
    {
        var game = new HeadlessGame();
        game.Do(new NewGameEvent(map, 20, 20));
        return game;
    }

    [GameDataFact]
    public void DrirrAndSiraJoinByTheirScriptsTest()
    {
        var game = NewGame(Base.Map.JirinaarTownHall);
        Assert.Equal(["Tom"], game.Members);

        game.Do(new DoScriptEvent(Base.Script.AkiirsMurder_113));
        Assert.Equal(["Tom", "Drirr"], game.Members);

        game.Do("switch Set Switch.Switch592");
        game.Do(new DoScriptEvent(Base.Script.BradirsExplanation_113));
        Assert.Equal(["Tom", "Drirr", "Sira"], game.Members);
    }

    [GameDataFact]
    public void HarrietJoinsByHerScriptTest()
    {
        var game = NewGame(Base.Map.CantosHouse);
        game.Do(new DoScriptEvent(Base.Script.MeetingAtCantos_322));
        Assert.Contains("Harriet", game.Members);
    }

    [GameDataFact]
    public void KhunagLeavesByTheScriptTest()
    {
        var game = NewGame(Base.Map.KengetBoss);
        game.Do("add_party_member PartyMember.Khunag");
        Assert.Contains("Khunag", game.Members);
        game.Do(new DoScriptEvent(Base.Script.KKShowdown_313));
        Assert.DoesNotContain("Khunag", game.Members);
    }

    [GameDataFact]
    public void PartyMembersSpeakOnlyWhenPresentTest()
    {
        var game = NewGame(Base.Map.TorontoBegin);
        Assert.True(game.Query(Parse("is_conscious PartyMember.Tom")));
        Assert.False(game.Query(Parse("is_conscious PartyMember.Drirr")));

        game.Do("add_party_member PartyMember.Drirr");
        Assert.True(game.Query(Parse("is_conscious PartyMember.Drirr")));
        game.Do("change_status PartyMember.Drirr Paralysed SetToMaximum");
        Assert.False(game.Query(Parse("is_conscious PartyMember.Drirr")));
    }

    static IQueryEvent<bool> Parse(string s) => (IQueryEvent<bool>)Event.Parse(s, out _);

    [GameDataFact]
    public void ConversationIsRememberedTest()
    {
        var game = NewGame(Base.Map.TorontoBegin);
        game.Observer.Texts.Clear();
        TalkOnce(game, "Riko");
        Assert.Contains("text 1", game.Observer.Texts);
        Assert.DoesNotContain("text 2", game.Observer.Texts);

        game.Observer.Texts.Clear();
        TalkOnce(game, "Riko");
        Assert.Contains("text 2", game.Observer.Texts);
        Assert.DoesNotContain("text 1", game.Observer.Texts);
    }

    [GameDataFact]
    public void ChangedEventSetIsUsedInConversationTest()
    {
        var game = NewGame(Base.Map.TorontoBegin);
        game.Do("change_eventset NpcSheet.Riko EventSet.Gerwad SetAmount");
        game.Do("ticker Ticker.Ticker207 SetAmount 8");
        game.Observer.Texts.Clear();
        TalkOnce(game, "Riko");
        Assert.Contains("text 3", game.Observer.Texts); // Riko has no such text at the start
        Assert.Equal((EventSetId)Base.EventSet.Gerwad, game.State.GetSheet(Base.NpcSheet.Riko).EventSetId);
    }

    [GameDataFact]
    public void EventsNameTheNewEventSetTest()
    {
        var game = new HeadlessGame();
        var events = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map)
            .Select(x => game.Assets.LoadMap(x))
            .Where(x => x != null)
            .SelectMany(x => x.Events)
            .Select(x => x.Event)
            .OfType<ChangeEventSetEvent>()
            .ToList();

        Assert.True(events.Count > 50);
        // The original has two leftovers that point to sets which don't exist
        Assert.InRange(events.Count(x => x.EventSet.IsNone || game.Assets.LoadEventSet(x.EventSet) == null), 0, 2);
    }

    [GameDataFact]
    public void ScriptsUseTheTextsOfTheirCallerTest()
    {
        var game = NewGame(Base.Map.TorontoBegin);
        var watcher = new ScriptWatcher();
        game.Exchange.Attach(watcher);
        game.Do(new DoScriptEvent(Base.Script.AkiirsMurder_113));
        Assert.Equal(((MapId)Base.Map.TorontoBegin).ToMapText(), watcher.Texts);

        game.Do("add_party_member PartyMember.Sira");
        game.Do("add_party_member PartyMember.Mellthas");
        game.Do("rest 8"); // Starts a script by way of Sira's event set
        Assert.Equal(((EventSetId)Base.EventSet.Sira2).ToEventText(), watcher.Texts);
    }

    class ScriptWatcher : Component
    {
        public StringSetId Texts { get; private set; }
        public ScriptWatcher() => On<TriggerChainEvent>(e =>
        {
            if (e.EventSet.Id.Type == AssetType.Script)
                Texts = e.EventSet.StringSetId;
        });
    }

    // His question is the only one in the data that offers a standard deed (to give him something) by itself
    [GameDataFact]
    public void ArgimGetsTheMusicCrystalTest()
    {
        var game = NewGame(Base.Map.TorontoBegin);
        game.Do("change_item PartyMember.Tom Item.TurqMusicCrystal AddAmount 1");
        game.Do("switch Set Switch.M122_ArgimRewardedParty");
        game.Do("switch Set Switch.M122_AskedArgimToMove");
        Assert.False(game.State.GetSwitch(Base.Switch.M122_GaveMusicToArgim));

        var name = game.Assets.LoadStringSafe(game.Assets.LoadItem(Base.Item.TurqMusicCrystal).Name);
        EventCoverageTests.Talk(game, Base.NpcSheet.Argim, BlockId.QueryItem, name);
        Assert.True(game.State.GetSwitch(Base.Switch.M122_GaveMusicToArgim));
        Assert.Equal(0, game.Party.GetItemCount(Base.Item.TurqMusicCrystal));
    }

    [GameDataFact]
    public void MembersOfThePartySayGoodbyeInTheirOwnWayTest()
    {
        var game = NewGame(Base.Map.TorontoBegin);
        game.Do("add_party_member PartyMember.Drirr");
        string Text(TextId id) => ConversationPlayer.Letters(string.Concat(game.Exchange.Resolve<ITextFormatter>().Format(id).GetBlocks().Select(x => x.Text)));

        var said = EventCoverageTests.Talk(game, Base.PartySheet.Drirr);
        Assert.Contains(said, x => x.Contains(Text(Base.SystemText.Dialog_SeeYouTom), StringComparison.Ordinal));

        said = EventCoverageTests.Talk(game, Base.NpcSheet.Riko);
        Assert.Contains(said, x => x.Contains(Text(Base.SystemText.Dialog_Farewell), StringComparison.Ordinal));
    }

    static void TalkOnce(HeadlessGame game, string npc)
    {
        // Riko speaks a language that Tom has to learn first
        var sheetId = AssetMapping.Global.EnumerateAssetsOfType(AssetType.NpcSheet).First(x => x.ToString() == "NpcSheet." + npc);
        var languages = game.Assets.LoadSheet(sheetId).Languages;
        ((CharacterSheet)game.State.GetSheet(Base.PartySheet.Tom)).Languages |= languages;

        var task = game.Exchange.RaiseA(new StartDialogueEvent(sheetId), null);
        for (int i = 0; i < 5; i++)
            game.Exchange.Raise(new DismissMessageEvent(), null);
        game.Exchange.Raise(new EndDialogueEvent(), null);
        game.Finish(() => task.IsCompleted, "talking to " + npc);
    }
}
