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

    /// <summary>The upper left corner of what is in the middle of the window, as large as the screen of the original</summary>
    static Vector2 Corner(HeadlessGame game)
    {
        var camera = Camera(game);
        const int statusBar = 48, guiScale = 2; // 720 x 480
        return new Vector2(camera.Position.X - 180, camera.Position.Y - statusBar / 2 * guiScale / camera.Magnification - 96);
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
        game.Run(4);
        var expected = new Vector2(125 * 16 + 16 - 180, 104 * 16 - 8 - 96);
        Assert.True(Vector2.Distance(expected, Corner(game)) < 1, $"{expected} {Corner(game)}");
        game.Do(new CameraMagnificationEvent(3.0f));
        game.Run(2);
        Assert.True(Vector2.Distance(expected, Corner(game)) < 1, $"{expected} {Corner(game)}"); // The status bar covers less of the map then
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
        var game = Start();
        game.Do(new CameraMagnificationEvent(3.0f));
        var seen = Watch(game, "do_script Script.205", 60);
        Assert.Contains((new Vector2(3360, 3300), 2.0f), seen);
        Assert.All(seen.Take(seen.Count - 1), x => Assert.Equal(2.0f, x.Size));
        game.Run(0.1f);
        Assert.Equal(3.0f, Camera(game).Magnification); // As the player likes it
    }
}
