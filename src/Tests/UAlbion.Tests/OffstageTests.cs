using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// Scenes send people just over the edge of the picture of the original, 360 pixels wide, and leave them there. In a wide window they stood at the edge, cut in
/// half
/// </summary>
[Collection(GameDataCollection.Name)]
public class OffstageTests
{
    sealed class View : IMapView
    {
        public MapArea Original { get; set; } = new(new Vector2(100, 0), new Vector2(460, 192));
        public MapArea Visible { get; set; } = new(new Vector2(60, 0), new Vector2(500, 192));
    }

    sealed class Ground(Func<int, int, bool> isWall) : IGround2D
    {
        public int Width => 100;
        public int Height => 100;
        public bool HasLargeFigures => false;
        public TileFlags GetFlags(int x, int y) => isWall(x, y) ? TileFlags.Solid : 0;
        public bool IsSomebodyAt(int x, int y, IMovementState except) => true;
        public bool CanPassBehind(int x, int y) => false;
        public bool CanPassInFront(int x, int y, bool isRightCorner) => false;
    }

    const float Picture = 1 / 60f;
    const float Speed = 80;
    readonly View _view = new();
    readonly Offstage _figure = new();
    Ground _ground = new((_, _) => false);
    bool _isDark;
    Vector2 _place;

    Offstage.Surroundings Around => new(_view, _ground, x => new MapArea(x, x + new Vector2(16, 32)), x => new MapArea(x, x + new Vector2(16, 32)), _isDark, Speed);

    List<float> Run(float seconds, Vector2 speed = default, bool isLed = true)
    {
        var shown = new List<float>();
        for (int i = 0; i < seconds / Picture; i++)
        {
            _place += speed * Picture;
            _figure.Update(Picture, _place, isLed, Around);
            shown.Add(_figure.IsHidden ? float.NaN : _figure.Shown.X);
        }

        return shown;
    }

    void Begin(float x)
    {
        _place = new Vector2(x, 96);
        _figure.Jump(_place, Around);
        Run(0.1f);
        Assert.Equal(Offstage.Stage.Here, _figure.State);
    }

    [Fact]
    public void HeGoesOnUntilNobodySeesHim()
    {
        Begin(160);
        var walk = Run(1, new Vector2(-Speed, 0)); // To 80, that is beyond the old picture and still in ours
        var rest = Run(1);
        Assert.Equal(80, _place.X, 3); // For the script he has stopped
        var way = walk.Concat(rest).TakeWhile(x => !float.IsNaN(x)).ToList();
        Assert.All(way.Zip(way.Skip(1)), x => Assert.InRange(x.First - x.Second, -0.01f, 1.5f)); // Always on in the same direction, never a jump
        Assert.InRange(way[^1], 43, 46); // He is 16 wide, our edge is at 60
        Assert.Equal(Offstage.Stage.Away, _figure.State);
        Assert.Equal(1, _figure.Opacity);
    }

    [Fact]
    public void AndComesBackFromThere()
    {
        HeGoesOnUntilNobodySeesHim();
        Run(5);
        var back = Run(1.5f, new Vector2(Speed, 0));
        Assert.True(float.IsNaN(back[0]) || back[0] < 46);
        Assert.All(back.Where(x => !float.IsNaN(x)).Zip(back.Where(x => !float.IsNaN(x)).Skip(1)), x => Assert.InRange(x.Second - x.First, 0, 2.7f)); // A little faster
        Assert.Equal((Offstage.Stage.Here, _place.X), (_figure.State, back[^1])); // And in the end he is where he should be
    }

    [Fact]
    public void NobodyWalksThroughAWall()
    {
        _ground = new Ground((x, _) => x <= 4);
        Begin(160);
        Run(1, new Vector2(-Speed, 0));
        Run(0.25f);
        Assert.Equal((Offstage.Stage.FadingOut, 80f), (_figure.State, MathF.Round(_figure.Shown.X)));
        Assert.InRange(_figure.Opacity, 0.5f, 0.9f);
        Run(0.5f);
        Assert.Equal(Offstage.Stage.Away, _figure.State);

        Run(0.1f, new Vector2(Speed, 0));
        Assert.Equal((Offstage.Stage.FadingIn, _place.X), (_figure.State, _figure.Shown.X));
        Run(1, new Vector2(Speed, 0));
        Assert.Equal((Offstage.Stage.Here, 1f), (_figure.State, _figure.Opacity));
    }

    /// <summary>A crowd that the camera hasn't reached yet, and somebody who is left behind by it: they stay as they are</summary>
    [Fact]
    public void WhoeverOnlyStandsThereIsSeen()
    {
        _isDark = true;
        _figure.Jump(_place = new Vector2(70, 96), Around);
        _isDark = false;
        Assert.All(Run(2), x => Assert.Equal(70, x));

        Begin(200);
        _view.Original = new MapArea(new Vector2(300, 0), new Vector2(660, 192));
        _view.Visible = new MapArea(new Vector2(150, 0), new Vector2(800, 192));
        Assert.All(Run(2), x => Assert.Equal(200, x));
    }

    [Fact]
    public void WhoeverIsPutThereWaitsUnseen()
    {
        Begin(200);
        _figure.Jump(_place = new Vector2(470, 96), Around);
        Assert.All(Run(1), x => Assert.True(float.IsNaN(x)));
        var walk = Run(3, new Vector2(-Speed / 2, 0));
        Assert.Contains(walk, x => x > 480); // From beyond our edge
        Assert.Equal((Offstage.Stage.Here, _place.X), (_figure.State, walk[^1]));
        _figure.Jump(_place = new Vector2(200, 96), Around); // Into the picture: at once, as in the original
        Assert.Equal((Offstage.Stage.Here, 200f), (_figure.State, _figure.Shown.X));
    }

    [Fact]
    public void AJumpOrTheEndIsNotSeen()
    {
        Begin(160);
        Run(1, new Vector2(-Speed, 0));
        _figure.Jump(_place = new Vector2(3000, 96), Around); // The script needs him elsewhere, he only goes out of sight
        Assert.Equal((Offstage.Stage.Leaving, 80f), (_figure.State, MathF.Round(_figure.Shown.X)));
        Run(2);
        Assert.Equal(Offstage.Stage.Away, _figure.State);

        Begin(160);
        Run(1, new Vector2(-Speed, 0));
        Assert.True(_figure.Vanish(Around));
        Run(2);
        Assert.Equal(Offstage.Stage.Away, _figure.State);
        _place = new Vector2(300, 96);
        Run(0.1f, default, false); // The scene is over, he goes about his business
        Assert.Equal(Offstage.Stage.FadingIn, _figure.State);
        Run(1, default, false);
        Assert.Equal(Offstage.Stage.Here, _figure.State);
        Assert.False(_figure.Vanish(Around));
    }

    /// <summary>With the shape of the original's screen nothing is different from before</summary>
    [Fact]
    public void NothingHappensInTheOldPicture()
    {
        _view.Visible = _view.Original;
        Begin(160);
        Assert.All(Run(1.5f, new Vector2(-Speed, 0)).Select((x, i) => (x, i)), x => Assert.Equal(160 - (x.i + 1) * Speed * Picture, x.x, 2));
        Run(1);
        Assert.Equal(Offstage.Stage.Away, _figure.State);
    }

    [GameDataTheory]
    [InlineData(1920, 0)]
    [InlineData(2560, 0)]
    [InlineData(2560, 2)] // Large figures
    public void TheMurderOfAkiir(int width, int peopleSize)
    {
        _ = HeadlessGame.LoadAssets(); // The names of the maps are only known then
        MapId map = Base.Map.JirinaarTownHall;
        var game = SceneEdgeAudit.Start(map, width, MapSize.Original);
        V.User.Gameplay.PeopleSize.Write(game.Exchange.Resolve<Api.Settings.ISettings>(), peopleSize);
        bool isOver = false;
        game.Exchange.Attach(new AdHocComponent("end", x => x.On<UAlbion.Game.Events.ScriptEndedEvent>(_ => isOver = true)));
        _ = game.Exchange.RaiseA(new DoScriptEvent(Base.Script.AkiirsMurder_113), null);
        var last = new Dictionary<string, (Vector2 At, float Still, bool HasBeenInside)>();
        int seen = 0;
        for (float time = 0; !isOver && time < 60; time += 0.05f)
        {
            game.Run(0.05f);
            game.Exchange.Raise(new DismissMessageEvent(), null);
            var view = game.Exchange.Resolve<IMapView>();
            foreach (var (name, sprite) in SceneEdgeAudit.Everybody(game))
            {
                var place = SceneEdgeAudit.Place(sprite);
                var old = last.GetValueOrDefault(name);
                bool isInside = SceneEdgeAudit.OriginalPlace(sprite).Overlaps(view.Original), isAtEdge = !isInside && place.Overlaps(view.Visible);
                float still = isAtEdge && old.HasBeenInside && old.At == place.From && game.Exchange.Resolve<IScreenFade>().IsDark == false ? old.Still + 0.05f : 0;
                Assert.True(still < 0.6f, $"{name} stands at {place.From / 16} at {time:F2} s");
                last[name] = (place.From, still, old.HasBeenInside || isInside);
                seen += isInside ? 1 : 0;
            }
        }

        Assert.True(isOver && seen > 1000);
    }

    /// <summary>All this is only for scenes. An event of the map may put somebody where only our picture reaches, and there he is seen</summary>
    [GameDataFact]
    public void WhoeverAnEventPutsThereIsSeen()
    {
        _ = HeadlessGame.LoadAssets();
        var game = SceneEdgeAudit.Start(Base.Map.JirinaarTownHall, 2560, MapSize.Original);
        game.Run(0.5f);
        var view = game.Exchange.Resolve<IMapView>();
        var (name, _) = SceneEdgeAudit.Everybody(game).First(x => x.Name.StartsWith("npc", StringComparison.Ordinal));
        int x = (int)(view.Original.To.X + view.Visible.To.X) / 32, y = (int)(view.Original.From.Y + view.Original.To.Y) / 32;
        game.Exchange.Raise(new UAlbion.Formats.ScriptEvents.NpcJumpEvent(byte.Parse(name[3..], System.Globalization.CultureInfo.InvariantCulture), x, y), null);
        for (int i = 0; i < 20; i++)
        {
            var sprite = SceneEdgeAudit.Everybody(game).Single(p => p.Name == name).Sprite; // From the first picture on
            Assert.False(SceneEdgeAudit.OriginalPlace(sprite).Overlaps(view.Original));
            Assert.True(SceneEdgeAudit.Place(sprite).Overlaps(view.Visible) && (sprite.Flags & Core.Visual.SpriteFlags.OpacityMask) == 0);
            game.Run(0.05f);
        }
    }
}
