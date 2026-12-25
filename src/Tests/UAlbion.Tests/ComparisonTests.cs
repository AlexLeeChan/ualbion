using UAlbion.Api.Eventing;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Questions of the data that compare numbers, where one can see what they have to mean. Works with the real maps.</summary>
[Collection(GameDataCollection.Name)]
public class ComparisonTests
{
    /// <summary>The sign at Bagga's shop in Beloveno names 8 in the morning and 10 in the evening</summary>
    [GameDataTheory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(21, true)]
    [InlineData(22, false)]
    public void TheShopIsOpenWhenTheSignSaysSo(int hour, bool isOpen)
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.Beloveno 11 44");
        game.Do(new SetTimeEvent { Time = game.State.Time.Date.AddHours(hour).AddMinutes(30) });
        game.Do(new TriggerMapTileEvent(TriggerType.Normal, 11, 41));
        MapId place = isOpen ? Base.Map.BaggaEquipment : Base.Map.Beloveno;
        Assert.Equal(place, game.Exchange.Resolve<IMapManager>().Current.MapId);
    }

    sealed class FixedRandom(int number) : ServiceComponent<IRandom>, IRandom { public int Generate(int max) => number % max; }

    /// <summary>The original compares a number from 0 to 99 with the sign that stands in the data, "at most 5" comes true once more than "less than 5"</summary>
    [GameDataTheory]
    [InlineData(1, 4, true)]
    [InlineData(1, 5, false)]
    [InlineData(2, 5, true)]
    [InlineData(2, 6, false)]
    [InlineData(5, 6, true)]
    [InlineData(5, 5, false)]
    [InlineData(0, 0, false)] // No sign, no comparison: the fireplace in Kariah's house never burns
    [InlineData(0, 4, false)]
    [InlineData(0, 99, false)]
    public void ChancesHaveASignToo(byte sign, int number, bool expected)
    {
        var game = new HeadlessGame(true, new FixedRandom(number));
        Assert.Equal(expected, game.Query(new QueryRandomChanceEvent(5, (QueryOperation)sign, 0)));
    }

    /// <summary>The hour of a day that may be shorter, 24 nearly everywhere</summary>
    [GameDataTheory]
    [InlineData(24, 20, 20)]
    [InlineData(18, 20, 2)]
    [InlineData(18, 17, 17)]
    public void TheHourIsTakenFromADayOfSoManyHours(byte hoursOfADay, int hour, ushort expected)
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Do(new SetTimeEvent { Time = game.State.Time.Date.AddHours(hour) });
        Assert.True(game.Query(new QueryHourEvent(QueryOperation.Equals, hoursOfADay, expected)));
    }

    /// <summary>The path of light in the old building of the Formers is forgotten when nobody goes on with it. The countdown ends at 0, a timer can't be less</summary>
    [GameDataFact]
    public void ThePathOfLightIsForgotten()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.OldFormerBuilding 11 9");
        game.Do("switch Clear Switch.Switch507");
        game.Do("ticker Ticker.M122_GlowingFloor_Count SetAmount 11");
        game.Do("ticker Ticker.M122_GlowingFloor_ResetCountdown SetAmount 2");
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(i < 2, game.State.GetTicker(Base.Ticker.M122_GlowingFloor_Count) == 11);
            game.Exchange.Raise(StepElapsedEvent.Instance, null);
        }

        Assert.True(game.State.GetSwitch(Base.Switch.Switch507));
    }
}
