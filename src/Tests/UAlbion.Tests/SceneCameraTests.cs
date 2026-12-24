using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Which part of the map is seen, above all in scenes. The original shows 360 x 192 pixels of it</summary>
[Collection(GameDataCollection.Name)]
public class SceneCameraTests
{
    static HeadlessGame Start(string place = "Map.TorontoBegin 31 76")
    {
        var (game, _) = SoundTestGame.Start(place);
        var window = (GameWindow)game.Exchange.Resolve<IGameWindow>();
        window.Resize(1, 1);
        window.Resize(720, 480); // Otherwise it doesn't know its scale
        return game;
    }

    static ICamera Camera(HeadlessGame game) => game.Exchange.Resolve<ISceneManager>().ActiveScene.Camera;

    /// <summary>
    /// The upper left corner of what is in the middle of the window, as large as the screen of the original, in its coordinates:
    /// our maps have a row and a column more in front
    /// </summary>
    static Vector2 Corner(HeadlessGame game)
    {
        var camera = Camera(game);
        const int statusBar = 48, guiScale = 2; // 720 x 480
        return new Vector2(camera.Position.X - 180 - 16, camera.Position.Y - statusBar / 2 * guiScale / camera.Magnification - 96 - 16);
    }

    static List<(Vector2 Corner, float Size)> Watch(HeadlessGame game, string e, float limit)
    {
        var result = new List<(Vector2, float)>();
        var task = game.Exchange.RaiseA(Event.Parse(e, out _), null);
        for (float time = 0; !task.IsCompleted && time < limit; time += 1 / 30.0f)
        {
            game.Exchange.Raise(new UAlbion.Game.Events.DismissMessageEvent(), null);
            game.Run(1 / 31.0f);
            result.Add((Corner(game), Camera(game).Magnification));
        }

        Assert.True(task.IsCompleted, $"{e} isn't over after {limit} s");
        return result;
    }

    [GameDataFact]
    public void PartyIsInTheMiddleTest()
    {
        var game = Start("Map.201 125 104");
        game.Do("party_jump 125 106"); // The camera follows
        game.Run(0.1f);
        game.Do("party_jump 125 104");
        game.Run(1);
        var expected = new Vector2(124 * 16 + 16 - 180, 103 * 16 + 15 - 8 - 96); // The lowest row of the square. Seen in the original
        Assert.True(Vector2.Distance(expected, Corner(game)) < 0.01f, $"{expected} {Corner(game)}");
        game.Do(new CameraMagnificationEvent(3.0f));
        game.Run(2);
        Assert.True(Vector2.Distance(expected, Corner(game)) < 0.01f, $"{expected} {Corner(game)}"); // The status bar covers less of the map then
    }

    /// <summary>The numbers in scripts are pixels, and each movement is done at once</summary>
    [GameDataFact]
    public void ScriptsMoveByPixelsTest()
    {
        var game = Start();
        var seen = Watch(game, "do_script Script.204", 60).Select(x => x.Corner).Distinct().ToList();
        Assert.True(seen.Contains(new Vector2(300, 300)) && seen.Contains(new Vector2(300, 300 + 24 * 4)), string.Join(' ', seen.Take(40)));
    }

    /// <summary>Animations that lie over the map contain parts of it, so the map needs the size and the place of the original</summary>
    [GameDataFact]
    public void AnimationsFitTheMapTest()
    {
        var game = Start("Map.243 200 200");
        game.Do(new CameraMagnificationEvent(3.0f));
        var seen = Watch(game, "do_script Script.205", 60);
        Assert.Contains((new Vector2(3360, 3300), 2.0f), seen);
        Assert.All(seen.Take(seen.Count - 1), x => Assert.Equal(2.0f, x.Size));
        game.Run(0.1f);
        Assert.Equal(3.0f, Camera(game).Magnification); // As the player likes it
    }

    /// <summary>What is beyond the edge of a map is never seen, neither in the game nor in scenes. Map 111 has 75 x 76 squares in the original</summary>
    [GameDataTheory]
    [InlineData(4, 5, 0, 0)]
    [InlineData(73, 73, 1200 - 360, 1216 - 192)]
    public void EdgesTest(int x, int y, float left, float top)
    {
        var game = Start($"Map.111 {x} {y}");
        var data = game.Exchange.Resolve<UAlbion.Game.IMapManager>().Current.MapData;
        Assert.Equal((76, 77), (data.Width, data.Height));
        game.Do(new CameraMagnificationEvent(2.0f)); // As large as in the original
        game.Do("party_jump " + x + " " + y);
        game.Run(4);
        Assert.Equal(new Vector2(left, top), Corner(game));

        game.Exchange.Raise(new CameraMagnificationEvent(4.0f), null); // Shows less, so it gets nearer
        game.Run(3);
        var near = Corner(game) + new Vector2(180, 96);
        Assert.InRange(near.X, left == 0 ? 90 : 1110, left == 0 ? 90 : 1110);

        game.Exchange.Raise(new UAlbion.Game.Events.SceneViewEvent(), null);
        game.Run(0.1f);
        Assert.Equal(new Vector2(left, top), Corner(game));
        game.Exchange.Raise(new UAlbion.Game.Events.SceneCameraMoveEvent(left == 0 ? 10 : -10, 0), null); // On the left and at the top the camera itself stops at the edge, on the right and below only the picture does
        Assert.Equal(new Vector2(left == 0 ? 10 : 840, top), Corner(game));
    }

    [Theory]
    [InlineData(50, 100, 66)]
    [InlineData(300, 100, 300)]
    [InlineData(990, 100, 966)]
    [InlineData(500, 2000, 516)] // Smaller than the window: in its middle
    public void KeepInsideTest(float x, float visible, float expected) =>
        Assert.Equal(expected, UAlbion.Game.Entities.CameraMotion2D.KeepInside(new Vector2(x, x), new Vector2(visible, visible), new Vector2(16, 16), new Vector2(1016, 1016)).X);
}
