using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Nights and long waits in which something happens. Works with the real maps.</summary>
[Collection(GameDataCollection.Name)]
public class NightTests
{
    const int Slot = 985;

    sealed class Listener : Component
    {
        public Listener(Action<TriggerChainEvent> action) => On(action);
    }

    static bool IsCampFireShown(HeadlessGame game) => ConversationPlayer.Descendants(game.State).OfType<RestingScreen>().Any();
    static MapId MapOf(HeadlessGame game) => game.Exchange.Resolve<IMapManager>().Current.MapId;
    static void Raise(HeadlessGame game, IEvent e) => game.Exchange.Raise(e, null);

    static HeadlessGame InTheHouseOfTheHunters(int hoursSinceInvitation)
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.HunterClan 64 62");
        game.Do("change_language PartyMember.Tom Iskai SetToMaximum");
        if (hoursSinceInvitation > 0)
        {
            game.Do("switch Set Switch.FestivalTimerActive");
            game.Do($"ticker Ticker.FestivalTimer SetAmount {hoursSinceInvitation}");
        }

        game.Run(0.5f);
        return game;
    }

    static bool IsTalking(HeadlessGame game) => ConversationPlayer
        .Descendants((IComponent)game.Exchange.Resolve<ISceneManager>().ActiveScene)
        .Any(x => x.GetType().Name == "ConversationOptionsWindow");

    // Reads on until something is the case
    static void Until(HeadlessGame game, Func<bool> isDone, Action look = null)
    {
        for (int i = 0; !isDone(); i++)
        {
            Assert.True(i < 6000, "never happens");
            game.Run(1 / 30f);
            look?.Invoke();
            if (i % 5 == 4)
                Raise(game, new DismissMessageEvent());
        }
    }

    static void WithSave(HeadlessGame game, Action deed)
    {
        var path = game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{Slot}");
        try
        {
            Raise(game, new SaveGameEvent(Slot, "test"));
            Assert.True(File.Exists(path));
            deed();
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".words");
        }
    }

    /// <summary>The murder must not be hidden behind the camp fire. Only the words before the way to the town hall stand in front of it</summary>
    [GameDataFact]
    public void TheMurderIsSeenByThoseWhoSleptAsWell()
    {
        var game = InTheHouseOfTheHunters(37);
        var before = game.State.Time;
        game.Exchange.RaiseA(new RestEvent(8), null);
        game.Run(0.1f);
        Assert.True(IsCampFireShown(game));
        Until(game, () => IsTalking(game), () => Assert.False(IsCampFireShown(game) && MapOf(game) != Base.Map.HunterClan));
        Assert.Equal((MapId)Base.Map.JirinaarTownHall, MapOf(game));

        // Frill hears a farewell, and the night is over although only three of eight hours have passed
        var player = new ConversationPlayer(BlockId.MainText, null);
        game.Exchange.Attach(player);
        player.Play(game, () => !IsTalking(game));
        Until(game, () => game.Exchange.Resolve<IEventManager>().Contexts.Count == 0);
        Assert.InRange((game.State.Time - before).TotalHours, 4.3, 4.9); // The scene takes 83 minutes
        Assert.False(IsCampFireShown(game));
    }

    /// <summary>Another scene of the map may begin in the night as well</summary>
    [GameDataFact]
    public void AnySceneTakesTheScreenFromTheCampFire()
    {
        var game = InTheHouseOfTheHunters(0);
        game.Exchange.RaiseA(new SleepAtInnEvent(50), null);
        Assert.True(IsCampFireShown(game));
        Raise(game, new DoScriptEvent(Base.Script.GiriaSeesTomIsUp_111));
        Assert.False(IsCampFireShown(game));
    }

    /// <summary>A game that is loaded in the middle of the night, or that ends there, leaves nothing of the night behind</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void NothingIsLeftOfTheNight(bool isOver)
    {
        var game = InTheHouseOfTheHunters(37);
        WithSave(game, () =>
        {
            game.Exchange.RaiseA(new RestEvent(8), null);
            game.Run(0.5f); // Tom says that it's time
            Assert.True(IsCampFireShown(game));
            Raise(game, isOver ? new GameOverEvent() : new LoadGameEvent(Slot));
            game.Run(0.5f);
            Assert.False(IsCampFireShown(game));
        });
    }

    /// <summary>Somebody loads while hours pass. In the loaded game people get tired like everybody else</summary>
    [GameDataFact]
    public void PeopleGetTiredAfterAnInterruptedWait()
    {
        var game = InTheHouseOfTheHunters(37);
        WithSave(game, () =>
        {
            game.Exchange.RaiseA(new ModifyHoursEvent(NumericOperation.AddAmount, 8), null);
            game.Run(0.5f); // Tom says that it's time
            Raise(game, new LoadGameEvent(Slot));
            game.Run(0.5f);
            int before = game.State.HoursSinceResting;
            for (int i = 0; i < 5; i++)
                game.State.Receive(HourElapsedEvent.Instance, null);
            Assert.Equal(before + 5, game.State.HoursSinceResting);
        });
    }

    /// <summary>
    /// Every hour has three chains in the desert, and the arrival in the old building of the Formers has six. If the first one leads away,
    /// then the others are no longer about the party
    /// </summary>
    [GameDataTheory]
    [InlineData("Map.Umajo 100 100", TriggerType.EveryHour, 3)]
    [InlineData("Map.OldFormerBuilding 11 9", TriggerType.MapInit, 6)]
    public void TheOtherChainsOfTheOldMapDontRun(string place, TriggerType trigger, int count)
    {
        var game = new HeadlessGame(true);
        game.Do("new_game " + place);
        game.Run(0.5f);
        int started = 0;
        bool leaves = false;
        MapId old = MapOf(game);
        game.Exchange.Attach(new Listener(e =>
        {
            if (e.Source.Trigger != trigger || e.Source.AssetId != (AssetId)old)
                return;
            started++;
            if (leaves)
                Raise(game, new LoadMapEvent(Base.Map.Jirinaar));
        }));

        IEvent reason = trigger == TriggerType.MapInit ? new MapInitEvent() : HourElapsedEvent.Instance;
        Raise(game, reason);
        Until(game, () => game.Exchange.Resolve<IEventManager>().Contexts.Count == 0);
        Assert.Equal(count, started);

        started = 0;
        leaves = true;
        Raise(game, reason);
        Until(game, () => game.Exchange.Resolve<IEventManager>().Contexts.Count == 0);
        Assert.Equal(1, started);
    }
}
