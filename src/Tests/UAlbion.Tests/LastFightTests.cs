using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using Xunit;
using static UAlbion.Base.MonsterSheet;

namespace UAlbion.Tests;

/// <summary>
/// The last enemy can't be beaten, it gives up when only a few of the party are left. With god mode nobody falls, so there its first blow has to do.
/// Without god mode nothing is different
/// </summary>
[Collection(GameDataCollection.Name)]
public class LastFightTests
{
    static readonly string[] Others = ["Drirr", "Sira", "Mellthas", "Harriet", "Khunag"];

    static void SetGodMode(TestFight fight, bool isOn) => V.User.Debug.GodMode.Write(fight.Game.Exchange.Resolve<ISettings>(), isOn);

    /// <param name="size">Of the party</param>
    /// <param name="isGod">God mode</param>
    /// <param name="standing">How many of them can still fight</param>
    static TestFight Open(int size, bool isGod, int standing)
    {
        var fight = new TestFight(Others.Take(size - 1).ToArray());
        SetGodMode(fight, isGod);
        if (size > 1) // It never goes for Tom if there is somebody else, so that one stands in front of it
        {
            fight.Place("Tom", 29);
            fight.Place("Drirr", 18);
        }

        fight.Set(PlayerCondition.Unconscious, Others.Take(size - 1).Append("Tom").Skip(standing).ToArray());
        fight.Start((AI, 12));
        fight.Change(12, x => x.Skills.CloseCombat.Current = 100);
        return fight;
    }

    static string Victim(int size) => size == 1 ? "Tom" : "Drirr";

    [GameDataTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public void WithGodModeItGivesUpAfterItsFirstBlow(int size)
    {
        var fight = Open(size, true, size);
        fight.Round();
        Assert.Equal(CombatResult.Surrender, fight.Result);
        Assert.True(fight.IsOver);
        Assert.All(Others.Take(size - 1).Append("Tom"), x => Assert.Equal((100, PlayerConditions.None), (fight.LifePoints(x), fight.Conditions(x))));
    }

    [GameDataTheory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(6, 4)]
    public void WithoutItItWaitsUntilOnlyAFewStand(int size, int few)
    {
        for (int standing = 1; standing <= size; standing++)
        {
            var fight = Open(size, false, standing);
            fight.Round();
            Assert.Equal(standing <= few ? CombatResult.Surrender : null, fight.Result);
            Assert.Equal(90, fight.LifePoints(Victim(size)));
        }
    }

    [GameDataTheory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public void GodModeDuringTheFight(int size)
    {
        // On: the blow that is taken away is the next one
        var fight = Open(size, false, size);
        fight.Round();
        Assert.Null(fight.Result);
        SetGodMode(fight, true);
        fight.Change(12, x => x.Skills.CloseCombat.Current = 0); // A blow that misses doesn't count
        fight.Round();
        Assert.Null(fight.Result);
        fight.Change(12, x => x.Skills.CloseCombat.Current = 100);
        fight.Round();
        Assert.Equal((CombatResult.Surrender, 90), (fight.Result, fight.LifePoints("Drirr")));

        // Off before it has hit anybody: as always
        fight = Open(size, true, size);
        fight.Change(12, x => x.Skills.CloseCombat.Current = 0);
        fight.Round();
        SetGodMode(fight, false);
        fight.Change(12, x => x.Skills.CloseCombat.Current = 100);
        fight.Round();
        Assert.Equal((null, 90), (fight.Result, fight.LifePoints("Drirr")));
    }

    /// <summary>The fight as it is in the game, with the enemy's own values, and what the map does afterwards</summary>
    [GameDataTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public void TheStoryGoesOn(int size)
    {
        var (normal, _) = Play(Math.Max(size, 2), false); // Tom alone is beaten with one blow there
        var (god, rounds) = Play(size, true);
        Assert.Contains(normal, x => x.Contains("Endgame", StringComparison.Ordinal));
        Assert.Equal(normal, god);
        Assert.InRange(rounds, 1, 5);
    }

    /// <summary>The events of the map from the end of the fight on. Everybody has only one life point, so without god mode it is over soon as well</summary>
    static (List<string> Events, int Rounds) Play(int size, bool isGod)
    {
        var fight = new TestFight(Others.Take(size - 1).ToArray());
        SetGodMode(fight, isGod);
        foreach (var name in Others.Take(size - 1).Append("Tom"))
            fight.Change(name, x => x.Combat.LifePoints.Current = x.Combat.LifePoints.Max = 1);
        fight.Game.Do(new LoadMapEvent(Base.Map.TorontoReactorWithAI));
        var map = (IEventSet)fight.Game.Assets.LoadMap(Base.Map.TorontoReactorWithAI);
        var node = map.Events.Single(x => x.Event is EncounterEvent { GroupId: var group } && group == Base.MonsterGroup.OneAI);
        fight.StartStory(map, node.Id, Base.Map.TorontoReactorWithAI);
        var events = new List<string>();
        fight.Game.Exchange.Attach(new AdHocComponent("story", x =>
        {
            void see(IEvent e) => events.Add(e.ToString());
            x.On<EndCombatEvent>(see);
            x.On<TextEvent>(see);
            x.On<SoundEvent>(see);
            x.On<DoScriptEvent>(see);
            x.On<TeleportEvent>(see);
            x.On<LoadMapEvent>(see);
        }));

        int rounds = 0;
        for (; fight.Result == null && rounds < 60; rounds++)
            fight.Round();
        Assert.Equal(CombatResult.Surrender, fight.Result);
        Assert.Equal(isGod ? size : size <= 3 ? 1 : 4, Others.Take(size - 1).Append("Tom").Count(x => fight.LifePoints(x) > 0));
        fight.FinishStory();
        return (events, rounds);
    }

    /// <summary>No other fight ends like this one</summary>
    [GameDataFact]
    public void ItIsTheOnlyOneThatGivesUp()
    {
        var game = new HeadlessGame();
        var groups = AssetMapping.Global.EnumerateAssetsOfType(AssetType.MonsterGroup)
            .Where(x => game.Assets.LoadMonsterGroup(x)?.Grid.Any(y => !y.IsNone && game.Assets.LoadSheet(y)?.UnkownC == 9) == true);
        Assert.Equal([(AssetId)(MonsterGroupId)Base.MonsterGroup.OneAI], groups);
    }
}
