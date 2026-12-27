using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Talks that lead into a scene, perhaps on another map. Works with the real conversations and maps.</summary>
[Collection(GameDataCollection.Name)]
public class TalkAndSceneTests
{
    static IEnumerable<IComponent> OnScreen(HeadlessGame game) => ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<ISceneManager>().ActiveScene);
    static bool IsTalking(HeadlessGame game) => OnScreen(game).OfType<Conversation>().Any();

    /// <summary>A scene in the middle of a talk brings its own texts along, whatever the other one has to say</summary>
    [GameDataFact]
    public void ASceneInATalkHasItsOwnTexts()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.JirinaarTownHall 57 24");
        game.Do("change_language PartyMember.Tom Iskai SetToMaximum");
        game.Run(0.5f);
        game.Exchange.RaiseA(new StartDialogueEvent(Base.NpcSheet.Janiis), null);
        game.Run(0.5f);
        for (int i = 0; i < 20; i++)
        {
            game.Exchange.Raise(new DismissMessageEvent(), null);
            game.Run(0.1f);
        }

        Assert.True(IsTalking(game));
        StringSetId texts = ((MapId)Base.Map.JirinaarTownHall).ToMapText();
        const ushort number = 161; // Of the narrator, after a fight in the same town hall
        var scene = new ScriptEventSet((ScriptId)Base.Script.BradirsExplanation_113, texts, [new EventNode(0, new TextEvent(number, TextLocation.NoPortrait, SheetId.None))]);
        game.Exchange.RaiseA(new TriggerChainEvent(scene, 0, new EventSource((MapId)Base.Map.JirinaarTownHall, UAlbion.Formats.Assets.Maps.TriggerType.Default)), null);
        game.Run(0.2f);
        var shown = string.Concat(OnScreen(game).OfType<UiTextBlock>().Select(x => x.Block.Text));
        var expected = game.Assets.LoadStringSafe(new StringId(texts, number))[..20];
        Assert.Contains(ConversationPlayer.Letters(expected), ConversationPlayer.Letters(shown));
    }

    /// <summary>
    /// After the fight Bradir is brought to the town hall. The talk with him is over then, but its window
    /// caught whatever the narrator says and looked for it among the things that Bradir can talk about
    /// </summary>
    [GameDataFact]
    public void BradirsExplanationCanBeRead()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.DjiFadhGuild 54 20");
        game.Do("change_language PartyMember.Tom Iskai SetToMaximum");
        game.Do("add_party_member PartyMember.Drirr");
        game.Do("change_eventset NpcSheet.Bradir EventSet.Bradir2 SetAmount");
        game.Do("change_item PartyMember.Tom Item.FineIskaiDagger AddAmount 1");
        var set = game.Assets.LoadEventSet(Base.EventSet.Bradir2);
        const int music = 47, fight = 48;
        Assert.IsType<EncounterEvent>(set.Events[fight].Event);
        set.Events[music].Next = set.Events[fight].Next; // Without the fight, that has tests of its own
        game.Run(0.5f);

        // Bradir is shown the dagger, and at once he tells everything
        var task = game.Exchange.RaiseA(new StartDialogueEvent(Base.NpcSheet.Bradir), null);
        var player = new ConversationPlayer(BlockId.QueryItem, "dagger");
        game.Exchange.Attach(player);
        var texts = new List<string>();
        for (int i = 0; !task.IsCompleted; i++)
        {
            Assert.True(i < 6000, "never ends, last texts: " + string.Join(" | ", texts.TakeLast(3)));
            game.Run(1 / 30f);
            bool hasArrived = game.Exchange.Resolve<IMapManager>().Current.MapId == Base.Map.JirinaarTownHall;
            Assert.False(hasArrived && IsTalking(game), "The talk goes on in the town hall");
            var text = string.Join(" ", OnScreen(game).OfType<UiTextBlock>().Select(x => x.Block.Text));
            if (hasArrived && text.Length > 0 && !texts.Contains(text))
                texts.Add(text);
            if (i % 5 != 4)
                continue;
            if (hasArrived)
                game.Exchange.Raise(new DismissMessageEvent(), null);
            else
                player.Step(game);
        }

        Assert.Equal((MapId)Base.Map.JirinaarTownHall, game.Exchange.Resolve<IMapManager>().Current.MapId);
        Assert.True(texts.Count > 15, $"{texts.Count} texts");
        Assert.DoesNotContain(texts, x => x.Contains("MISSING", StringComparison.Ordinal));
        Assert.Contains("PartyMember.Sira", game.Party.StatusBarOrder.Select(x => x.Id.ToString()));
        Assert.True(game.Exchange.Resolve<IClock>().IsRunning);

        // What was shown to Bradir is remembered, although the talk was over when the chain ended
        ItemId dagger = Base.Item.FineIskaiDagger;
        Assert.True(game.State.IsEventUsed(new VisitedEvent((SheetId)Base.NpcSheet.Bradir, ActionType.AskAboutItem, (ushort)dagger.Id)));

        // And one can talk to somebody else again
        game.Exchange.RaiseA(new StartDialogueEvent(Base.NpcSheet.Janiis), null);
        game.Run(0.5f);
        Assert.True(IsTalking(game));
        Assert.Empty(game.Observer.Errors);
    }
}
