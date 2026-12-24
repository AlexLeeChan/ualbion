using UAlbion.Formats.Assets.Sheets;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

// Short names like A1 beside the tests number the rules of the original.
[Collection(GameDataCollection.Name)]
public class PortraitNumberTests
{
    [GameDataFact] // P1 to P3
    public void NumbersOnThePortraitsTest()
    {
        var player = new WildernessPlayer("Drirr");
        player.Game.Do("change PartyMember.Tom Health SubtractAmount 4");
        player.Game.Do("change PartyMember.Drirr Health AddAmount 7");
        Assert.Equal([new LifePointsChangedEvent(Base.PartyMember.Tom, -4), new LifePointsChangedEvent(Base.PartyMember.Drirr, 7)], player.Numbers);

        // What was given, not what was missing. And none when somebody falls or gets up again
        player.Change("Tom", x => x.Combat.LifePoints.Current = 98);
        player.Game.Exchange.Raise(new HealEvent(Base.PartyMember.Tom, 50), null);
        Assert.Equal((100, new LifePointsChangedEvent(Base.PartyMember.Tom, 50)), (player.Life("Tom"), player.Numbers[^1]));
        player.Game.Do("change PartyMember.Tom Health SubtractAmount 100");
        player.Game.Do("change PartyMember.Tom Health AddAmount 5");
        Assert.Equal(3, player.Numbers.Count);
        Assert.Equal((5, (PlayerConditions)0), (player.Life("Tom"), player.Conditions("Tom")));
    }
}
