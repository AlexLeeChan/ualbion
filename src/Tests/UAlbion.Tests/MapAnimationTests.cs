using UAlbion.Api.Eventing;
using UAlbion.Game;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Every map says how fast its colours and squares move</summary>
[Collection(GameDataCollection.Name)]
public class MapAnimationTests
{
    [GameDataTheory]
    [InlineData("Map.124 10 10", 0, 16.0)] // 0 stands for 5
    [InlineData("Map.113 107 24", 12, 6.67)]
    [InlineData("Map.122 37 6", 9, 8.89)] // 3D
    [InlineData("Map.148 9 15", 1, 20)] // Once per picture at the most
    [InlineData("Map.164 5 5", 255, 0)]
    public void PaceTest(string place, int number, double stepsPerSecond)
    {
        var game = new HeadlessGame(true);
        game.Do($"new_game {place}");
        game.Run(0.5f);
        Assert.Equal(number, game.Exchange.Resolve<IMapManager>().Current.MapData.FrameRate);

        int steps = 0;
        game.Exchange.Attach(new AdHocComponent("steps", x => x.On<SlowClockEvent>(_ => steps++)));
        game.Run(6);
        Assert.Equal(stepsPerSecond, steps / 6.0, 0.4);
    }
}
