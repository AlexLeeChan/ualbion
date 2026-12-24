using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The feast in the town hall of Jirinaar begins 40 hours after the invitation, wherever the party is and whatever it does. Works with the real maps.</summary>
[Collection(GameDataCollection.Name)]
public class FestivalTests
{
    static HeadlessGame Invited(int hours)
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.Jirinaar 56 16");
        game.Do("change_language PartyMember.Tom Iskai SetToMaximum");
        game.Do("switch Set Switch.FestivalTimerActive");
        game.Do($"ticker Ticker.FestivalTimer SetAmount {hours}");
        game.Run(0.5f);
        return game;
    }

    static int Hours(HeadlessGame game) => game.State.GetTicker(Base.Ticker.FestivalTimer);

    /// <summary>Everything that can be read until the game goes on, or until somebody waits for an answer</summary>
    static List<string> Read(HeadlessGame game, Func<bool> isDone)
    {
        var texts = new List<string>();
        for (int i = 0; !isDone(); i++)
        {
            Assert.True(i < 6000, "never ends, last texts: " + string.Join(" | ", texts.TakeLast(3)));
            game.Run(1 / 30f);
            var text = string.Join(" ", OnScreen(game).OfType<UiTextBlock>().Select(x => x.Block.Text));
            if (text.Length > 0 && !texts.Contains(text))
                texts.Add(text);

            if (i % 5 == 4)
                game.Exchange.Raise(new DismissMessageEvent(), null);
        }

        return texts;
    }

    static IEnumerable<IComponent> OnScreen(HeadlessGame game) => ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<ISceneManager>().ActiveScene);
    static bool IsTalking(HeadlessGame game) => OnScreen(game).Any(x => x.GetType().Name == "ConversationOptionsWindow");

    /// <summary>The texts of this scene belong to the town hall, not to the hour that brought the party there</summary>
    [GameDataFact]
    public void TheMurderCanBeRead()
    {
        var game = Invited(39);
        game.Exchange.RaiseA(new ModifyHoursEvent(NumericOperation.AddAmount, 1), null);
        var texts = Read(game, () => IsTalking(game)); // Frill
        Assert.Equal((MapId)Base.Map.JirinaarTownHall, game.Exchange.Resolve<IMapManager>().Current.MapId);
        Assert.True(texts.Count > 20, $"{texts.Count} texts");
        Assert.DoesNotContain(texts, x => x.Contains("MISSING", StringComparison.Ordinal));
        Assert.Contains("PartyMember.Drirr", game.Party.StatusBarOrder.Select(x => x.Id.ToString()));
        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>Whoever waits is called when it's time, and doesn't wait any longer. The hours come one after the other</summary>
    [GameDataFact]
    public void TheFeastEndsTheWaiting()
    {
        var game = Invited(36);
        var before = game.State.Time;
        game.Exchange.RaiseA(new ModifyHoursEvent(NumericOperation.AddAmount, 12), null);
        game.Run(0.5f);
        Assert.Single(game.Exchange.Resolve<IEventManager>().Contexts, x => x.EventSet?.Id == (AssetId)(EventSetId)Base.EventSet.FestivalTime);
        Read(game, () => IsTalking(game));
        Assert.Equal(40, Hours(game));
        Assert.Equal(1, game.Observer.Seen.OfType<TeleportEvent>().Count());
        Assert.InRange((game.State.Time - before).TotalHours, 5.3, 5.5); // The scene takes 83 minutes in the original
    }
}
