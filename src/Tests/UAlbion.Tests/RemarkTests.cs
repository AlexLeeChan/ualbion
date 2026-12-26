using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// Somebody of the party puts in a word while the party talks with somebody else. Such a remark came up behind the
/// text of the other one, and no click could close either of them
/// </summary>
[Collection(GameDataCollection.Name)]
public class RemarkTests(ITestOutputHelper output)
{
    static IEnumerable<IEventNode> Following(IEventNode node)
    {
        for (int i = 0; i < 8 && node.Next != null; i++)
            yield return node = node.Next;
    }

    /// <summary>What is said before, if anything is, and the remark. All of those in the talks of the game</summary>
    static List<(IEventSet Set, TextEvent Before, TextEvent Remark)> Remarks(IAssetManager assets)
    {
        var all = new List<(IEventSet, TextEvent, TextEvent)>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet))
        {
            if (assets.LoadEventSet(id) is not { } set)
                continue;

            foreach (var node in set.Events)
                if (node.Event is TextEvent { Location: TextLocation.PortraitLeft or TextLocation.PortraitLeft2 or TextLocation.PortraitLeft3 or TextLocation.Visible } remark)
                    all.Add((set, set.Events.FirstOrDefault(x => x.Event is TextEvent { Location: TextLocation.NoPortrait } && Following(x).Contains(node))?.Event as TextEvent, remark));
        }

        return all;
    }

    static MouseGame InATalk(string language = null, PartyMemberId companion = default)
    {
        var game = new MouseGame("Map.TorontoBegin 31 76");
        if (language != null)
            game.Raise(new SetLanguageEvent(language));
        if (!companion.IsNone && game.Game.Party[companion] == null)
            game.Game.Do(new AddPartyMemberEvent(companion, 0, 0));
        var tom = (UAlbion.Formats.Assets.Sheets.CharacterSheet)game.Game.State.GetSheet(Base.PartySheet.Tom);
        tom.Languages |= game.Game.State.GetSheet(Base.NpcSheet.Riko).Languages;
        _ = game.Exchange.RaiseA(new StartDialogueEvent((AssetId)(SheetId)Base.NpcSheet.Riko), null);
        for (int i = 0; i < 10 && Answers(game) == null; i++)
        {
            game.Raise(new DismissMessageEvent());
            game.Frames(10);
        }

        Answers(game).IsActive = false; // As when one has been chosen
        game.Frame();
        return game;
    }

    static PartyMemberId GetSpeaker(TextEvent e) => e.Speaker.Type == AssetType.PartySheet ? new PartyMemberId(AssetType.PartyMember, e.Speaker.Id) : (PartyMemberId)Base.PartyMember.Tom;
    static ConversationOptionsWindow Answers(MouseGame game) => game.Game.Windows.OfType<ConversationOptionsWindow>().SingleOrDefault();
    static List<IComponent> Windows(MouseGame game) => [.. game.Game.Windows, .. ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<IConversationManager>()).OfType<TextDialog>()];
    static List<UiText> Texts(IComponent window) => ConversationPlayer.Descendants(window).OfType<UiText>().ToList();

    /// <summary>In every language: the long ones have a scroll bar, and not the same ones have it everywhere. Each click has to do something, until all has been said</summary>
    [GameDataFact]
    public void EveryRemarkInATalkCanBeClosed()
    {
        var assets = new HeadlessGame(true);
        var remarks = Remarks(assets.Assets);
        Assert.True(remarks.Count >= 60 && remarks.Count(x => x.Before != null) >= 20 && remarks.Any(x => x.Before != null && x.Set.Id == (AssetId)(EventSetId)Base.EventSet.SebaiLiWrinn), $"{remarks.Count}, {remarks.Count(x => x.Before != null)}");
        var wrong = new List<string>();
        foreach (var language in assets.Exchange.Resolve<IModApplier>().AvailableLanguages.ToList())
        {
            int shown = 0, pages = 0, longOnes = 0;
            MouseGame game = null;
            PartyMemberId last = default;

            // Whoever says it has to be there
            foreach (var (set, before, remark, speaker) in remarks.Select(x => (x.Set, x.Before, x.Remark, Speaker: GetSpeaker(x.Remark))).OrderBy(x => x.Speaker.Id))
            {
                if (game == null || speaker != last)
                    game = InATalk(language.Id, speaker);
                last = speaker;

                var events = new[] { before, remark }.Where(x => x != null).ToArray();
                var nodes = events.Select((x, i) => new EventNode((ushort)i, x)).ToArray();
                for (int i = 1; i < nodes.Length; i++)
                    nodes[i - 1].Next = nodes[i];

                var chain = game.Exchange.RaiseA(new TriggerChainEvent(new TestEventSet(set.StringSetId, nodes), 0, new EventSource(set.Id, TriggerType.Default)), null);
                game.Frames(2);
                Assert.True(game.Exchange.Resolve<IConversationManager>().Conversation != null, $"The talk is over before {set.Id} {remark}, number {shown} in {language.Id}");
                bool wasSeen = false;
                int clicks = 0;
                for (; clicks < 40 && !chain.IsCompleted; clicks++)
                {
                    var window = Windows(game).OfType<TextDialog>().SingleOrDefault();
                    wasSeen |= window != null;
                    (int, int) place = window == null ? (180, 100) : clicks % 2 == 0 ? (180, 15) : (100, 12); // On the text that waits
                    game.Point(place);
                    var state = window == null ? null : Texts(window).Select(x => x.ScrollOffset).ToList();
                    game.Click();
                    game.Frames(10);
                    if (window != null && window.IsSubscribed && state.SequenceEqual(Texts(window).Select(x => x.ScrollOffset)))
                        break; // Nothing has happened
                }

                if (!chain.IsCompleted || !wasSeen)
                {
                    wrong.Add($"{language.Id} {set.Id} {remark}: {(wasSeen ? "stays after" : "not seen,")} {clicks} clicks");
                    game = null; // A new talk
                }

                shown++;
                pages += clicks;
                longOnes += clicks > events.Length ? 1 : 0;
            }

            output.WriteLine($"{language.Id}: {shown} remarks, {pages} clicks, {longOnes} times more than one page");
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count}: {string.Join("\n", wrong.Take(10))}");
    }

    /// <summary>Whatever else can come up during a talk is above it as well: it gets the click in its middle</summary>
    [GameDataFact]
    public void EverythingNewIsOnTop()
    {
        var game = InATalk();
        IEvent[] all =
        [
            new TextEvent(1, TextLocation.PortraitLeft3, SheetId.None), new ShowMessageEvent(Base.SystemText.InvMsg_ThisIsAVitalItem), new WaitForClickEvent(), new TextEvent(1, TextLocation.Visible, SheetId.None)
        ];
        foreach (var e in all)
        {
            var before = Windows(game);
            var task = game.Exchange.RaiseA(e, null);
            game.Frame();
            var window = (UAlbion.Game.Gui.Controls.Dialog)Windows(game).Except(before).Single();
            Assert.True(before.OfType<UAlbion.Game.Gui.Controls.Dialog>().All(x => x.Depth < window.Depth), $"{e}");
            game.Point((180, 12));
            for (int i = 0; i < 10 && !task.IsCompleted; i++)
            {
                game.Click();
                game.Frames(10);
            }

            Assert.True(task.IsCompleted, $"{e}");
        }
    }
}
