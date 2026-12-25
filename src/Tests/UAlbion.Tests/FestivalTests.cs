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

/// <summary>
/// The feast in the town hall of Jirinaar begins 40 hours after the invitation, but nobody is woken up for it. Seen in the original with a night from
/// the 33rd to the 44th hour: the call comes at the first full hour in which the party is awake. Works with the real maps.
/// </summary>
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
        game.Exchange.Raise(HourElapsedEvent.Instance, null);
        var texts = Read(game, () => IsTalking(game)); // Frill
        Assert.Equal((MapId)Base.Map.JirinaarTownHall, game.Exchange.Resolve<IMapManager>().Current.MapId);
        Assert.True(texts.Count > 20, $"{texts.Count} texts");
        Assert.DoesNotContain(texts, x => x.Contains("MISSING", StringComparison.Ordinal));
        Assert.Contains("PartyMember.Drirr", game.Party.StatusBarOrder.Select(x => x.Id.ToString()));
        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>The chain of an hour doesn't fill the log. But this one lasts for the whole feast, and what happens there belongs into it</summary>
    [GameDataFact]
    public void TheFeastIsInTheLog()
    {
        var game = Invited(39);
        var levels = new List<LogLevel>();
        game.Exchange.Attach(new AdHocComponent("log", x => x.On<SetLogLevelEvent>(e => levels.Add(e.Level))));
        game.Exchange.Raise(HourElapsedEvent.Instance, null);
        Assert.NotEmpty(game.Exchange.Resolve<IEventManager>().Contexts); // Waits for something
        Assert.Contains(LogLevel.Warning, levels);
        Assert.Equal(LogLevel.Info, levels[^1]);
    }

    /// <summary>The hours of the night count, but the call comes in the morning, and only once</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void NobodyIsCalledWhileHeSleepsOrWaits(bool sleeps)
    {
        var game = Invited(33);
        var before = game.State.Time;
        game.Do(sleeps ? new RestEvent(11) : new ModifyHoursEvent(NumericOperation.AddAmount, 11));
        Assert.Equal((MapId)Base.Map.Jirinaar, game.Exchange.Resolve<IMapManager>().Current.MapId);
        Assert.InRange((game.State.Time - before).TotalHours, 11, 11.5);
        Assert.Equal(44, Hours(game));

        before = game.State.Time;
        game.Exchange.Raise(HourElapsedEvent.Instance, null);
        Assert.Single(game.Exchange.Resolve<IEventManager>().Contexts, x => x.EventSet?.Id == (AssetId)(EventSetId)Base.EventSet.FestivalTime);
        Read(game, () => IsTalking(game));
        Assert.Equal(45, Hours(game));
        Assert.Equal(1, game.Observer.Seen.OfType<TeleportEvent>().Count());
        Assert.InRange((game.State.Time - before).TotalMinutes, 78, 90); // Time goes on in scenes: 83 minutes in the original
    }
}
