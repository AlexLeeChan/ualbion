using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game;
using UAlbion.Game.Combat;
using Xunit;

namespace UAlbion.Tests;

/// <summary>What varies from one monster to the next (Clone_monster_data)</summary>
[Collection(GameDataCollection.Name)]
public class MonsterValuesTests
{
    sealed class Extremes : ServiceComponent<IRandom>, IRandom
    {
        public int Asked { get; private set; }
        public bool IsHighest { get; set; }
        public int Generate(int max) { Asked++; return IsHighest ? max - 1 : 0; }
    }

    /// <summary>
    /// Only the life points vary. Of the speed five in a hundred less would cost most of them a whole step in every round
    /// </summary>
    [GameDataFact]
    public void OnlyTheLifePointsVary()
    {
        var random = new Extremes();
        var game = new HeadlessGame(random: random);
        if (game.Exchange.Resolve<IMonsterFactory>() == null)
            game.Exchange.Attach(new MonsterFactory());
        var factory = game.Exchange.Resolve<IMonsterFactory>();
        var assets = game.Exchange.Resolve<IAssetManager>();
        int steps = 0, lifeVaries = 0;
        foreach (MonsterId id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.MonsterSheet).Select(x => (MonsterId)x))
        {
            if (assets.LoadSheet(id) is not { } sheet || sheet.Attributes.Speed.Current == 0)
                continue;

            int before = random.Asked;
            var monster = factory.BuildMonster(id, 0);
            Assert.Equal(sheet.Attributes.Enumerate().Count() + sheet.Skills.Enumerate().Count() + 1, random.Asked - before); // One number each, as before
            game.Exchange.Attach(monster);
            Assert.Equal(sheet.Attributes.Speed.Current, monster.Effective.Attributes.Speed.Current);

            // Some carry things that make them better or worse, so with the smallest numbers against the largest ones, where nothing was ever taken away
            random.IsHighest = true;
            var other = factory.BuildMonster(id, 0);
            random.IsHighest = false;
            game.Exchange.Attach(other);
            Assert.Equal(Values(other), Values(monster));
            Assert.True(other.Effective.Combat.LifePoints.Current >= monster.Effective.Combat.LifePoints.Current);
            if (CombatGrid.Steps(sheet.Attributes.Speed.Current * 95 / 100) != CombatGrid.Steps(sheet.Attributes.Speed.Current))
                steps++;
            if (monster.Effective.Combat.LifePoints.Current < sheet.Combat.LifePoints.Current)
                lifeVaries++;
        }

        Assert.True(steps > 0 && lifeVaries > 0);
    }

    static ushort[] Values(Monster x) =>
        [.. ((CharacterAttributes)x.Effective.Attributes).Enumerate().Concat(((CharacterSkills)x.Effective.Skills).Enumerate()).Select(y => y.Current)];
}
