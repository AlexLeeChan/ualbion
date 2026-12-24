using UAlbion.Formats.Assets.Sheets;
using Xunit;

namespace UAlbion.Tests;

// Short names like A1 beside the tests number the rules of the original.
[Collection(GameDataCollection.Name)]
public class LevelTests
{
    [GameDataFact] // L1 to L5
    public void EverybodyWithEnoughExperienceRisesTest()
    {
        var player = new WildernessPlayer("Drirr", "Sira");
        foreach (var name in new[] { "Tom", "Drirr", "Sira" })
            player.Change(name, x => (x.Combat.ExperiencePoints, x.Combat.LifePoints.Current) = (50000, 5));
        player.Change("Drirr", x => x.Combat.Conditions |= PlayerConditions.Unconscious);
        player.Change("Sira", x => (x.Attributes.Intelligence.Current, x.Magic.SpellPoints.Current) = (61, 1));
        var (tom, drirr) = (player["Tom"].Level, player["Drirr"].Level);

        player.Game.Do("change PartyMember.Tom Experience AddAmount 1");
        Assert.True(player["Tom"].Level > tom + 5);
        Assert.Equal(drirr, player["Drirr"].Level); // Unconscious
        var sira = player["Sira"]; // She got nothing, but she had enough all the time
        Assert.Equal(sira.Level * (sira.SpellPointsPerLevel + 2), sira.Magic.SpellPoints.Max);
        Assert.Equal((5, 1), (sira.Combat.LifePoints.Current, sira.Magic.SpellPoints.Current)); // No healing
        Assert.Equal(sira.Level * sira.LifePointsPerLevel, sira.Combat.LifePoints.Max);
        Assert.Equal(2, player.Messages.Count); // One window for each, no matter how many levels

        player.Change("Drirr", x => x.Combat.Conditions = 0);
        player.Game.Do("change PartyMember.Tom Experience AddAmount 1");
        Assert.True(player["Drirr"].Level > drirr);
        Assert.Equal(3, player.Messages.Count);
    }
}
