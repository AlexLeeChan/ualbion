using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// Scenes move the camera twenty times a second, e.g. two pixels each time while a ship sails. In between everybody else goes on in thirds, so the
/// camera has to do the same, or the ship trembles
/// </summary>
[Collection(GameDataCollection.Name)]
public class CameraGlideTests(ITestOutputHelper output)
{
    static HeadlessGame Start(string place)
    {
        var (game, _) = SoundTestGame.Start(place);
        var window = (GameWindow)game.Exchange.Resolve<IGameWindow>();
        window.Resize(1, 1);
        window.Resize(720, 480); // Otherwise it doesn't know its scale
        return game;
    }

    static ICamera Camera(HeadlessGame game) => game.Exchange.Resolve<ISceneManager>().ActiveScene.Camera;
    static Vector2 Place(HeadlessGame game) => new(Camera(game).Position.X, Camera(game).Position.Y);

    static void Frame(HeadlessGame game, float seconds)
    {
        game.Exchange.Raise(new BeginFrameEvent(), null);
        game.Exchange.Raise(new EngineUpdateEvent(seconds), null);
        game.Exchange.Raise(new LayoutEvent(), null);
        game.Exchange.FlushQueuedEvents();
    }

    /// <summary>Each picture of a scene: where the camera is, and somebody who acts in it</summary>
    static List<(Vector2 Camera, Vector2? Actor)> Watch(HeadlessGame game, string e, string actor, float limit, float rate)
    {
        var result = new List<(Vector2, Vector2?)>();
        var task = game.Exchange.RaiseA(Event.Parse(e, out _), null);
        for (float time = 0; !task.IsCompleted && time < limit; time += 1 / rate)
        {
            game.Exchange.Raise(new DismissMessageEvent(), null);
            Frame(game, 1 / rate);
            var sprite = SceneEdgeAudit.Everybody(game).Where(x => x.Name == actor).Select(x => x.Sprite).FirstOrDefault();
            result.Add((Place(game), sprite == null ? null : new Vector2(sprite.Position.X, sprite.Position.Y)));
        }

        Assert.True(task.IsCompleted, $"{e} isn't over after {limit} s");
        return result;
    }

    /// <summary>From Jirinaar to Gratogel: the ship stays in the same place of the picture, and the sea goes by in even steps</summary>
    [GameDataTheory]
    [InlineData("Map.200 97 138", "do_script Script.16", "npc85", 1100, 60, 2303)]
    [InlineData("Map.200 97 138", "do_script Script.16", "npc85", 1100, 30, 0)]
    [InlineData("Map.200 97 138", "do_script Script.16", "npc85", 1100, 75, 0)]
    [InlineData("Map.200 97 138", "do_script Script.16", "npc85", 1100, 144, 0)]
    [InlineData("Map.201 5 205", "do_script Script.17", "npc43", 170, 60, 643)]
    public void TheShipDoesNotTrembleTest(string place, string scene, string ship, int way, int rate, int pictures)
    {
        var game = Start(place);
        game.Run(0.5f);
        var seen = Watch(game, scene, ship, 200, rate);
        if (pictures > 0) // As long as it was when the camera jumped
            Assert.Equal(pictures, seen.Count);

        int from = Enumerable.Range(1, seen.Count - 1).First(i => seen[i].Camera != seen[i - 1].Camera && Vector2.Distance(seen[i].Camera, seen[i - 1].Camera) < 8);
        int to = from; // Until the camera jumps back to the party
        while (to + 1 < seen.Count && Vector2.Distance(seen[to + 1].Camera, seen[to].Camera) < 8)
            to++;

        while (seen[to].Camera == seen[to - 1].Camera)
            to--;

        var sail = seen.GetRange(from, to - from - 1); // With the last picture the scene is over, and the camera goes back to the party
        output.WriteLine($"{seen.Count} pictures, {from} to {to}");
        output.WriteLine("camera " + string.Join(' ', sail.Take(24).Select(x => $"{x.Camera.X - sail[0].Camera.X:0.00}")));
        output.WriteLine("ship on the screen " + string.Join(' ', sail.Take(24).Select(x => $"{(x.Actor - x.Camera)?.X:0.00}")));

        Assert.InRange(Vector2.Distance(sail[0].Camera, sail[^1].Camera), way * 0.8f, way * 1.2f);
        var steps = sail.Zip(sail.Skip(1), (a, b) => b.Camera - a.Camera).ToList();
        var ways = sail.Zip(sail.Skip(1), (a, b) => (b.Actor - b.Camera) - (a.Actor - a.Camera)).Select(x => x ?? Vector2.Zero).ToList();
        output.WriteLine($"camera: longest step {steps.Max(x => x.Length()):0.00}, standing {steps.Count(x => x == Vector2.Zero)} of {steps.Count}; ship: longest jump on the screen {ways.Max(x => x.Length()):0.00}");
        output.WriteLine("trembles at " + string.Join(' ', ways.Select((x, i) => (x, i)).Where(x => x.x.Length() > 0.02f).Take(12).Select(x => $"{x.i}: {x.x.X:0.00} {x.x.Y:0.00}")));
        Assert.True(steps.Max(x => x.Length()) < 1.1f * MathF.Ceiling(60.0f / rate), "the camera jumps");
        Assert.True(ways.Max(x => x.Length()) < 0.02f, "the ship trembles");
    }

    static void Script(HeadlessGame game, params string[] lines)
    {
        var events = lines.Select((x, i) => new EventNode((ushort)i, Event.Parse(x, out _))).ToArray();
        for (int i = 0; i < events.Length - 1; i++) events[i].Next = events[i + 1];
        var map = game.Exchange.Resolve<UAlbion.Game.IMapManager>().Current;
        var set = new ScriptEventSet(new ScriptId(AssetType.Script, 1), map.MapId.ToMapText(), events);
        game.Exchange.Raise(new TriggerChainEvent(set, 0, new EventSource(map.MapId, TriggerType.Default)), null);
    }

    /// <summary>After each picture the camera is where it was before it learned to glide. What is far is done at once, and behind a frozen map all of it</summary>
    [GameDataFact]
    public void EachPictureEndsInTheRightPlaceTest()
    {
        var game = Start("Map.201 125 104");
        game.Run(0.5f);
        var start = Place(game);
        game.Exchange.Raise(new CameraLockEvent(), null);
        game.Exchange.Raise(new StopClockEvent(), null); // In a scene the time only goes on with its updates
        void Expect(float x, float y) => Assert.True(Vector2.Distance(start + new Vector2(x, y), Place(game)) < 0.011f, $"{x} {y} {Place(game) - start}");

        game.Exchange.Raise(new SceneCameraMoveEvent(4, -2), null);
        var update = game.Exchange.RaiseA(new GameUpdateEvent(1), null);
        Frame(game, 1 / 60.0f);
        Expect(4 / 3.0f, -2 / 3.0f);
        Frame(game, 1 / 60.0f);
        Assert.False(update.IsCompleted);
        Expect(8 / 3.0f, -4 / 3.0f);

        // Somebody opens the menu: nothing moves meanwhile
        game.Exchange.Raise(new StopClockEvent(), null);
        for (int i = 0; i < 10; i++) Frame(game, 1 / 60.0f);
        Expect(8 / 3.0f, -4 / 3.0f);
        game.Exchange.Raise(new StartClockEvent(), null);
        Frame(game, 1 / 60.0f);
        Assert.True(update.IsCompleted);
        Expect(4, -2);

        game.Exchange.Raise(new SceneCameraMoveEvent(3, 0), null); // Two orders for the same picture
        game.Exchange.Raise(new SceneCameraMoveEvent(0, 5), null);
        update = game.Exchange.RaiseA(new GameUpdateEvent(1), null);
        for (int i = 0; i < 3; i++) Frame(game, 1 / 60.0f);
        Assert.True(update.IsCompleted);
        Expect(7, 3);

        game.Exchange.Raise(new SceneCameraMoveEvent(-6, 0), null); // One order for two pictures, e.g. when the party is caught in Khamulon
        update = game.Exchange.RaiseA(new GameUpdateEvent(2), null);
        for (int i = 1; i <= 6; i++)
        {
            Assert.False(update.IsCompleted);
            Frame(game, 1 / 60.0f);
            Expect(7 - i, 3);
        }

        Assert.True(update.IsCompleted);
        game.Exchange.Raise(new SceneCameraMoveEvent(6, 0), null); // And then the camera stays
        update = game.Exchange.RaiseA(new GameUpdateEvent(10), null);
        for (int i = 0; i < 3; i++) Frame(game, 1 / 60.0f);
        Expect(7, 3);
        while (!update.IsCompleted) Frame(game, 1 / 60.0f);
        Expect(7, 3);

        game.Exchange.Raise(new SceneCameraMoveEvent(25, 0), null);
        Frame(game, 1 / 1000.0f);
        Expect(32, 3);

        game.Exchange.Raise(new SceneCameraMoveEvent(6, 0), null); // The scene ends in the middle of it
        game.Exchange.Raise(new CameraUnlockEvent(), null);
        game.Exchange.Raise(new CameraLockEvent(), null);
        Frame(game, 1 / 1000.0f);
        Expect(38, 3);
    }

    /// <summary>
    /// Nobody has locked the camera, so the scene sends it away and the party draws it back, by an eighth of the way in whole pixels (script 40).
    /// The way back counts from where the scene wants the camera: 4 - 1, 7 - 1, 10 - 2, 12 - 2
    /// </summary>
    [GameDataFact]
    public void ThePartyDrawsItBackTest()
    {
        var game = Start("Map.201 125 104");
        game.Run(2);
        game.Exchange.Raise(new StopClockEvent(), null);
        Frame(game, 1 / 1000.0f);
        var start = Place(game);
        var view = game.Exchange.Resolve<UAlbion.Game.Entities.IMapView>();
        var original = view.Original.From;
        foreach (var expected in new[] { 3, 6, 8, 10 })
        {
            game.Exchange.Raise(new SceneCameraMoveEvent(0, 4), null);
            var update = game.Exchange.RaiseA(new GameUpdateEvent(1), null);
            for (int i = 0; i < 3; i++) Frame(game, 1 / 60.0f);
            Assert.True(update.IsCompleted);
            Assert.Equal(expected, Place(game).Y - start.Y, 0.02f);
            Assert.Equal(expected, view.Original.From.Y - original.Y, 0.02f);
        }

        for (int i = 0; i < 20; i++) Frame(game, 1 / 60.0f); // A text stands
        Assert.Equal(10, Place(game).Y - start.Y, 0.02f);
    }

    /// <summary>Whoever sends the camera somewhere else doesn't want the rest of the old way. What the original shows is known at once</summary>
    [GameDataTheory]
    [InlineData("scene")]
    [InlineData("party")]
    [InlineData("game")]
    [InlineData("frozen")]
    public void NothingIsLeftOfTheWayTest(string how)
    {
        var game = Start("Map.201 125 104");
        game.Run(0.5f);
        game.Exchange.Raise(new CameraLockEvent(), null);
        game.Exchange.Raise(new StopClockEvent(), null);
        void Jump()
        {
            if (how == "scene") game.Exchange.Raise(new SceneCameraJumpEvent(1000, 900), null);
            else if (how == "party") game.Exchange.Raise(new PartyJumpEvent(100, 90), null);
            else game.Exchange.Raise(new CameraJumpEvent(100, 90), null);
        }

        Jump();
        Frame(game, 1 / 1000.0f);
        var goal = Place(game);
        var view = game.Exchange.Resolve<UAlbion.Game.Entities.IMapView>();
        var original = view.Original.From;
        if (how == "frozen")
            game.Exchange.Raise(new ShowPictureEvent((PictureId)Base.Picture.Boop, 0, 0), null);

        game.Exchange.Raise(new SceneCameraMoveEvent(6, 6), null);
        Assert.Equal(original + new Vector2(6, 6), view.Original.From);
        if (how == "frozen")
        {
            Frame(game, 1 / 1000.0f);
            Assert.Equal(goal + new Vector2(6, 6), Place(game));
            return;
        }

        Jump();
        _ = game.Exchange.RaiseA(new GameUpdateEvent(1), null);
        for (int i = 0; i < 4; i++) Frame(game, 1 / 60.0f);
        Assert.Equal(goal, Place(game));
        Assert.Equal(original, view.Original.From);
    }

    const string Variable = "UALBION_CAMERA_AUDIT";
    sealed class AuditFactAttribute : FactAttribute
    {
        public AuditFactAttribute() => Skip = GameDataFactAttribute.Reason ?? (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)) ? $"Writes to the file in {Variable}" : null);
    }

    /// <summary>All scenes that move the camera, tick by tick: the camera, and everybody who is seen</summary>
    [AuditFact]
    public void Write()
    {
        using var file = new System.IO.StreamWriter(Environment.GetEnvironmentVariable(Variable)!);
        var assets = HeadlessGame.LoadAssets().Resolve<UAlbion.Formats.IAssetManager>();
        foreach (var (script, map) in SceneEdgeAudit.Scenes().Where(x => assets.LoadScript(new ScriptId(AssetType.Script, x.Script)).Any(y => y is CameraMoveEvent or CameraJumpEvent)))
        {
            var game = SceneEdgeAudit.Start(map, 1920, default);
            for (int i = 0; i < 40; i++)
            {
                game.Exchange.Raise(new DismissMessageEvent(), null);
                game.Run(0.05f);
            }

            var task = game.Exchange.RaiseA(new DoScriptEvent(new ScriptId(AssetType.Script, script)), null);
            for (int i = 0; !task.IsCompleted && i < 60 * 200; i++)
            {
                game.Exchange.Raise(new DismissMessageEvent(), null);
                Frame(game, 1 / 60.0f);
                if (game.Exchange.Resolve<UAlbion.Game.IMapManager>()?.Current?.MapId != map)
                    continue;

                var people = SceneEdgeAudit.Everybody(game).Select(x => FormattableString.Invariant($"{x.Name}:{x.Sprite.Position.X:0.##},{x.Sprite.Position.Y:0.##}"));
                file.WriteLine(FormattableString.Invariant($"{script}\t{map.Id}\t{i}\t{Place(game).X:0.###}\t{Place(game).Y:0.###}\t") + string.Join(' ', people));
            }

            file.WriteLine($"# {script} {map.Id} {(task.IsCompleted ? "over" : "NOT OVER")}");
        }
    }
}
