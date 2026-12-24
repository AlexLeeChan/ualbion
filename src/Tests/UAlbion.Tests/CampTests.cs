using System.Linq;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

// Short names like A1 beside the tests number the rules of the original.
[Collection(GameDataCollection.Name)]
public class CampTests
{
    [GameDataFact] // N2, N3, N6
    public void NightOutsideTest()
    {
        var player = new WildernessPlayer("Sira");
        player.Change("Tom", x => (x.Inventory.Rations.Amount, x.Attributes.Stamina.Current) = (4, 45));
        player.Change("Sira", x => (x.Magic.SpellPoints.Current, x.Magic.SpellPoints.Max, x.Attributes.MagicTalent.Current, x.Combat.Conditions) = (0, 20, 30, PlayerConditions.Unconscious));
        player.Change("Sira", x => x.Combat.LifePoints.Current = 0);
        player.SetTime(12);
        player.Camp();
        Assert.True(player.HasSeenThePicture);
        Assert.False(player.IsPictureShown);
        Assert.Equal((10 + 50 + 3, 50), (player.Life("Tom"), player.Life("Sira")));
        Assert.Equal(10 + 2, player["Sira"].Magic.SpellPoints.Current);
        Assert.Equal((PlayerConditions)0, player.Conditions("Sira")); // Awake again
        Assert.Equal((0, 0), (player.Food("Tom"), player.Food("Sira")));
        Assert.Equal([new LifePointsChangedEvent(Base.PartyMember.Tom, 53)], player.Numbers); // P1, P3
        Assert.Equal(20, player.Game.State.Time.Hour);
        Assert.Equal(0, player.Game.State.HoursSinceResting);
    }

    [GameDataTheory] // N4
    [InlineData(6, 0, 0, 0, 0, 0, 3)]
    [InlineData(0, 0, 7, 0, 0, 1, 3)]
    [InlineData(3, 1, 1, 1, 0, 0, 2)] // Five rations are enough for two
    [InlineData(1, 0, 0, 1, 0, 0, 0)]
    [InlineData(5, 5, 5, 3, 3, 3, 3)]
    [InlineData(0, 4, 5, 0, 1, 2, 3)] // Not 0 and 3, because the original counts twice as many heads at first
    public void TheyShareTheirFoodTest(int tom, int drirr, int sira, int tomLeft, int drirrLeft, int siraLeft, int fed)
    {
        var player = new WildernessPlayer("Drirr", "Sira");
        string[] names = ["Tom", "Drirr", "Sira"];
        foreach (var (name, food) in names.Zip([tom, drirr, sira]))
            player.Change(name, x => x.Inventory.Rations.Amount = (ushort)food);
        player.Camp();
        Assert.Equal((tomLeft, drirrLeft, siraLeft), (player.Food("Tom"), player.Food("Drirr"), player.Food("Sira")));
        Assert.Equal(names.Select((_, i) => i < fed ? 60 : 10), names.Select(player.Life)); // Those who come last go hungry
        Assert.Equal(1 + 3 - fed, player.Messages.Count); // A window for each of them
    }

    [GameDataFact] // N5
    public void UntilDawnTest()
    {
        var player = new WildernessPlayer();
        foreach (var (hour, minute, expected) in new[] { (22, 23, 7), (3, 59, 7), (4, 10, 12), (18, 59, 2), (19, 0, 7) })
        {
            player.SetTime(hour, minute);
            player.Camp();
            Assert.Equal((expected, minute), (player.Game.State.Time.Hour, player.Game.State.Time.Minute));
        }
    }
}
