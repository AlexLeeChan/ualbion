using System.Linq;
using UAlbion.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Where the party can sleep and wait. Works with the real maps.</summary>
[Collection(GameDataCollection.Name)]
public class RestTests
{
    static IMap Map(HeadlessGame game) => game.Exchange.Resolve<IMapManager>().Current;
    static int Monsters(HeadlessGame game) => Enumerable.Range(0, 96).Count(i => game.State.Npcs[i]?.Id.Type == AssetType.MonsterGroup && !game.State.IsNpcDisabled(MapId.None, (byte)i));

    static double HoursOfSleep(HeadlessGame game)
    {
        for (int i = 0; i < 3; i++) // Nobody wants to sleep again after less than three hours
            game.State.Receive(HourElapsedEvent.Instance, null);
        var before = game.State.Time;
        game.Do(new RestEvent());
        return (game.State.Time - before).TotalHours;
    }

    /// <summary>The old building of the Formers has fourteen groups of monsters, but none of them is near the entrance</summary>
    [GameDataFact]
    public void MonstersFarAwayDontDisturbTheSleep()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.OldFormerBuilding 11 9");
        game.Run(0.5f);
        Assert.True(Monsters(game) > 5, $"{Monsters(game)} groups");
        Assert.False(Map(game).IsPartyWatched);
        Assert.InRange(HoursOfSleep(game), 7.9, 8.5);
    }

    /// <summary>But whoever is being watched stays awake</summary>
    [GameDataFact]
    public void NobodySleepsWhileAMonsterIsWatching()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.OldFormerBuilding 15 34"); // Two squares from the krondir
        for (int i = 0; i < 40 && !Map(game).IsPartyWatched; i++)
            game.Run(0.05f);
        Assert.True(Map(game).IsPartyWatched, $"{game.Party.Leader.GetPosition()} {game.State.Npcs[15].Id} {game.Scene} {string.Join(", ", game.Exchange.Resolve<IEventManager>().Contexts)}");
        Assert.InRange(HoursOfSleep(game), 0, 0.5);

        // A beaten one watches nobody any more. Nobody could rest in a dungeon after the first fight, until it was entered again
        game.Do(new ModifyNpcOffEvent(SwitchOperation.Set, 15, MapId.None));
        game.Run(0.2f);
        Assert.False(Map(game).IsPartyWatched);
        Assert.InRange(HoursOfSleep(game), 7.9, 8.5);
    }
}
