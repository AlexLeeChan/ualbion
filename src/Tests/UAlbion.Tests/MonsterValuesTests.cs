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
    sealed class Lowest : ServiceComponent<IRandom>, IRandom
    {
        public int Asked { get; private set; }
        public int Generate(int max) { Asked++; return 0; }
    }

    /// <summary>The speed decides how many squares somebody walks in a round. Five in a hundred less cost most of them a whole one, in the original it never varies</summary>
    [GameDataFact]
    public void SpeedIsAlwaysTheSame()
    {
        var random = new Lowest();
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
            if (CombatGrid.Steps(sheet.Attributes.Speed.Current * 95 / 100) != CombatGrid.Steps(sheet.Attributes.Speed.Current))
                steps++;
            if (monster.Effective.Combat.LifePoints.Current < sheet.Combat.LifePoints.Current)
                lifeVaries++;
        }

        Assert.True(steps > 0 && lifeVaries > 0);
    }
}
