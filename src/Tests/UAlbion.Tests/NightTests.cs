using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Scenes;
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

    static HeadlessGame InTheHouseOfTheHunters()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.HunterClan 64 62");
        game.Run(0.5f);
        return game;
    }

    /// <summary>None of the chains of the original disturbs the sleep, but those of others could: something happens in a certain hour</summary>
    static void InHour(HeadlessGame game, int hour, Action deed)
    {
        int passed = 0;
        game.Exchange.Attach(new Listener(e =>
        {
            if (e.Source.Trigger == TriggerType.EveryHour && ++passed == hour)
                deed();
        }));
    }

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

    sealed class SlowHour : Component
    {
        public List<string> Log { get; } = [];
        public SlowHour() => OnAsync<HourElapsedEvent>(async _ =>
        {
            Log.Add("begins");
            await RaiseA(new WallClockTimerEvent(0.2f));
            Log.Add("ends");
        });
    }

    /// <summary>What an hour brings is over before the next one begins, or its texts would all come at once</summary>
    [GameDataFact]
    public void TheHoursComeOneAfterTheOther()
    {
        var game = InTheHouseOfTheHunters();
        var hours = new SlowHour();
        game.Exchange.Attach(hours);
        game.Exchange.RaiseA(new ModifyHoursEvent(NumericOperation.AddAmount, 3), null);
        Assert.True(game.State.IsWaiting);
        game.Run(1);
        Assert.False(game.State.IsWaiting);
        Assert.Equal(["begins", "ends", "begins", "ends", "begins", "ends"], hours.Log);
    }

    /// <summary>Whoever is led to another map sees it, not the camp fire, and the rest of the night is dropped</summary>
    [GameDataFact]
    public void TheNightEndsWithAChangeOfTheMap()
    {
        var game = InTheHouseOfTheHunters();
        var before = game.State.Time;
        InHour(game, 3, () =>
        {
            Assert.True(IsCampFireShown(game));
            Raise(game, new LoadMapEvent(Base.Map.JirinaarTownHall));
            Assert.False(IsCampFireShown(game));
        });

        game.Do(new RestEvent(8));
        Assert.Equal((MapId)Base.Map.JirinaarTownHall, MapOf(game));
        Assert.InRange((game.State.Time - before).TotalHours, 3, 3.5);
        Assert.False(IsCampFireShown(game));
        Assert.False(game.State.IsWaiting);
    }

    /// <summary>Another scene of the map may begin in the night as well</summary>
    [GameDataFact]
    public void AnySceneTakesTheScreenFromTheCampFire()
    {
        var game = InTheHouseOfTheHunters();
        game.Exchange.RaiseA(new SleepAtInnEvent(50), null);
        Assert.True(IsCampFireShown(game));
        Raise(game, new DoScriptEvent(Base.Script.GiriaSeesTomIsUp_111));
        Assert.False(IsCampFireShown(game));
    }

    /// <summary>A game that is loaded at the first message of the night, or that ends there, leaves nothing of the night behind</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void NothingIsLeftOfTheNight(bool isOver)
    {
        var game = InTheHouseOfTheHunters();
        WithSave(game, () =>
        {
            game.Exchange.RaiseA(new SleepAtInnEvent(50), null); // "The party rests..."
            game.Run(0.5f);
            Assert.True(IsCampFireShown(game));
            Raise(game, isOver ? new GameOverEvent() : new LoadGameEvent(Slot));
            game.Run(0.5f);
            Assert.False(IsCampFireShown(game));
        });
    }

    /// <summary>
    /// Everybody dies in his sleep, after the menu at the bed has stopped the clock. The night is over with it, and the time stands still in the main
    /// menu, until another game begins. There nothing covers the picture of the menu
    /// </summary>
    [GameDataFact]
    public void TimeStandsStillAfterTheEnd()
    {
        var game = InTheHouseOfTheHunters();
        var clock = game.Exchange.Resolve<IClock>();
        InHour(game, 2, () => Raise(game, Event.Parse("change Target.Everyone Health SetToMinimum", out _)));
        Assert.True(clock.IsRunning);
        var before = game.State.Time;
        var bed = new Bed();
        game.Exchange.Attach(bed);
        bed.Sleep(8);
        Assert.False(clock.IsRunning);
        Until(game, () => game.Scene == SceneId.MainMenu);
        game.Run(1);
        Assert.True(game.Observer.IsGameOver);
        Assert.False(clock.IsRunning);
        Assert.Equal(2, (game.State.Time - before).TotalHours, 0.01);
        Assert.False(game.Exchange.Resolve<IVideoManager>().IsMapFrozen); // The last picture of the film

        game.Do("new_game Map.HunterClan 64 62");
        before = game.State.Time;
        game.Run(1);
        Assert.True(clock.IsRunning);
        Assert.True(game.State.Time > before);
    }

    /// <summary>The menu of a bed stops the clock and waits for the end of the night</summary>
    sealed class Bed : GameComponent
    {
        public void Sleep(ushort hours) => _ = WithFrozenClock(this, x => x.RaiseA(new RestEvent(hours)));
    }

    /// <summary>Another game begins while hours pass. There people get tired like everybody else</summary>
    [GameDataFact]
    public void PeopleGetTiredAfterAnInterruptedWait()
    {
        var game = InTheHouseOfTheHunters();
        WithSave(game, () =>
        {
            var saved = game.State.Time;
            InHour(game, 2, () => Raise(game, new LoadGameEvent(Slot)));
            game.Exchange.RaiseA(new ModifyHoursEvent(NumericOperation.AddAmount, 8), null);
            game.Run(0.5f);
            Assert.False(game.State.IsWaiting);
            Assert.InRange((game.State.Time - saved).TotalHours, 0, 0.1); // The other hours don't pass there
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
