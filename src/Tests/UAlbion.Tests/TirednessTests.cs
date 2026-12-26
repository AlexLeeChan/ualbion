using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

// Short names like A1 beside the tests number the rules of the original.
[Collection(GameDataCollection.Name)]
public class TirednessTests
{
    /// <summary>In the middle of a scene nobody says that he is tired, and nobody collapses (Do_camp_logic). The hours count all the same</summary>
    [GameDataFact]
    public void NobodyIsTiredInAScene()
    {
        var player = new WildernessPlayer("Drirr");
        player.SetTime(8);
        player.Hours(24);
        var end = new AlbionTaskCore("End of the scene");
        player.Game.Exchange.Attach(new AdHocComponent("scene", x => x.OnAsync<WaitForClickEvent>(_ => end.UntypedTask)));
        var scene = new ScriptEventSet(new ScriptId(AssetType.Script, 1), default, [new EventNode(0, new WaitForClickEvent())]);
        player.Game.Exchange.Raise(new TriggerChainEvent(scene, 0, new EventSource(MapId.None, TriggerType.Default)), null);
        Assert.True(player.Game.Exchange.Resolve<IEventManager>().IsInScript());
        player.Hours(4);
        Assert.Equal(0, player.CountMessages(Base.SystemText.Misc_EveryoneIsGettingTired));
        Assert.Equal(28, player.Game.State.HoursSinceResting);
        end.Complete();
        Assert.False(player.Game.Exchange.Resolve<IEventManager>().IsInScript());
        player.Hours(4);
        Assert.Equal(2, player.CountMessages(Base.SystemText.Misc_EveryoneIsGettingTired));
    }

    [GameDataFact] // H4 to H6
    public void TirednessTest()
    {
        var player = new WildernessPlayer("Drirr");
        player.Change("Tom", x => (x.Attributes.Strength.Current, x.Attributes.Speed.Current, x.Skills.CloseCombat.Current) = (50, 51, 33));
        player.Change("Tom", x => x.Attributes.Speed.Backup = 7); // From the last time, the original leaves it there
        player.Change("Drirr", x => x.Combat.Conditions = PlayerConditions.Unconscious);
        player.SetTime(8);
        player.Hours(24);
        Assert.Equal(0, player.CountMessages(Base.SystemText.Misc_EveryoneIsGettingTired));
        player.Hours(24);
        Assert.Equal(12, player.CountMessages(Base.SystemText.Misc_EveryoneIsGettingTired)); // Every other hour
        Assert.Equal((PlayerConditions)0, player.Conditions("Tom"));

        player.Hours(2);
        Assert.Equal(PlayerConditions.Exhausted, player.Conditions("Tom"));
        Assert.Equal(PlayerConditions.Unconscious, player.Conditions("Drirr"));
        Assert.Equal((37, 25, 16), (player["Tom"].Attributes.Strength.Current, player["Tom"].Attributes.Speed.Current, player["Tom"].Skills.CloseCombat.Current));
        Assert.Equal(1, player.CountMessages(Base.SystemText.Misc_EverybodyIsExhausted));

        player.Change("Tom", x => x.Combat.LifePoints.Current = 19);
        player.Hours(2);
        Assert.Equal(18, player.Life("Tom")); // 10 %
        player.Change("Tom", x => x.Combat.LifePoints.Current = 9);
        player.Hours(2);
        Assert.Equal(9, player.Life("Tom")); // Less than a point

        player.Camp();
        Assert.Equal((50, 51, 33), (player["Tom"].Attributes.Strength.Current, player["Tom"].Attributes.Speed.Current, player["Tom"].Skills.CloseCombat.Current));
        Assert.Equal((PlayerConditions)0, player.Conditions("Tom"));
    }

    [GameDataFact] // H6, H7, N7
    public void WhenNobodyGetsTiredTest()
    {
        var player = new WildernessPlayer();
        player.Hours(5);
        Assert.Equal(5, player.Game.State.HoursSinceResting);

        player.Game.Do(new LoadMapEvent(Base.Map.Jirinaar)); // Towns only let one wait
        player.Answer(new PartyWaitEvent(), 1);
        Assert.Equal(5, player.Game.State.HoursSinceResting);

        player.Game.Do(new LoadMapEvent(Base.Map.TorontoBegin));
        player.Hours(3);
        Assert.Equal(5, player.Game.State.HoursSinceResting); // In the spaceship

        player.Game.Do("modify_hours AddAmount 2");
        Assert.Equal(0, player.Game.State.HoursSinceResting);
    }

    [GameDataFact] // H3, P2
    public void PoisonTest()
    {
        var player = new WildernessPlayer("Drirr");
        player.Change("Tom", x => x.Combat.Conditions = PlayerConditions.Poisoned);
        player.Change("Drirr", x => x.Combat.Conditions = PlayerConditions.Poisoned | PlayerConditions.Unconscious);
        foreach (var (roll, expected) in new[] { (0, 9), (1, 8), (5, 3), (4, 0) })
        {
            player.Dice.Other = roll;
            player.Hour();
            Assert.Equal((expected, 10), (player.Life("Tom"), player.Life("Drirr")));
        }

        Assert.Contains(6, player.Dice.Asked);
        Assert.Equal([-1, -1, -5], player.Numbers.Select(x => x.Amount)); // None when he falls
        Assert.True((player.Conditions("Tom") & PlayerConditions.Unconscious) != 0);
    }

    /// <summary>The leader falls, and while the player is asked for a new one the others fall too: then it is over at once</summary>
    [GameDataFact]
    public void EverybodyFallsInTheSameHourTest()
    {
        var player = new WildernessPlayer("Drirr");
        player.Dice.Other = 5;
        foreach (var name in new[] { "Tom", "Drirr" })
            player.Change(name, x => (x.Combat.LifePoints.Current, x.Combat.Conditions) = (3, PlayerConditions.Poisoned));
        player.Game.Exchange.Raise(HourElapsedEvent.Instance, null);
        for (int i = 0; i < 5; i++)
            player.Game.Exchange.Raise(new RespondEvent(1), null);
        Assert.Equal((0, 0), (player.Life("Tom"), player.Life("Drirr")));
        Assert.True(player.Game.Observer.IsGameOver);
    }

    [GameDataFact] // H2
    public void ShieldsBelongToPeopleTest()
    {
        var player = new WildernessPlayer("Drirr", "Sira");
        player.Game.Do(new AddActiveSpellEvent(Base.PartyMember.Sira, 1, 3, 40));
        player.Game.Do("remove_party_member PartyMember.Drirr 1 0");
        Assert.Equal(40, player.Game.State.GetActiveSpellPct(Base.PartyMember.Sira, 1));
        player.Game.Do(new AddActiveSpellEvent(Base.PartyMember.Sira, 1, 9, 90)); // No effect as long as the first one lasts
        player.Hours(2);
        Assert.Equal((40, 1), (player.Game.State.GetActiveSpellPct(Base.PartyMember.Sira, 1), player.Game.State.GetActiveSpellHours(Base.PartyMember.Sira, 1)));
        player.Hour();
        Assert.Equal(0, player.Game.State.GetActiveSpellPct(Base.PartyMember.Sira, 1));
    }
}
