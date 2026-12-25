using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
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
