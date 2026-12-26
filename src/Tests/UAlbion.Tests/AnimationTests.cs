using System;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Flic;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Scenes;
using UAlbion.Game.Events;
using UAlbion.Game.Combat;
using UAlbion.Game.State;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>The animations of the story</summary>
[Collection(GameDataCollection.Name)]
public class AnimationTests(ITestOutputHelper output)
{
    /// <summary>
    /// How long every animation lasts. The original waits speed * 6 / 100 sixtieths of a second for each picture (Start_animation).
    /// </summary>
    [GameDataFact]
    public void DurationOfAnimationsTest()
    {
        var (game, _) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        for (int id = 1; id <= 19; id++)
        {
            var flic = game.Assets.LoadVideo(new VideoId(AssetType.Video, id));
            float expected = flic.Frames * FlicPlayer.GetTicks(flic.Speed) / 60.0f;
            float measured = SoundTestGame.Measure(game, $"play_anim {id} 0 0 1 3", 60);
            output.WriteLine($"R8 {id} {(Base.Video)id} {flic.Frames} pictures {flic.Speed} ms: {expected:f2} s, measured {measured:f2} s");
            Assert.Equal(expected, measured, 0.1f);
            Assert.Empty(game.Observer.Errors);
        }
    }

    [Theory]
    [InlineData(67, 4)]
    [InlineData(83, 4)]
    [InlineData(100, 6)]
    [InlineData(200, 12)]
    [InlineData(5, 1)]
    public void SpeedTest(uint milliseconds, uint ticks) => Assert.Equal(ticks, FlicPlayer.GetTicks(milliseconds));

    static FlicAnimation Animation(HeadlessGame game) =>
        ConversationPlayer.Descendants((VideoManager)game.Exchange.Resolve<IVideoManager>()).OfType<FlicAnimation>().LastOrDefault();

    /// <summary>Nothing is seen before "play", which shows as many pictures as it says. What was drawn stays until the map comes back.</summary>
    [GameDataFact]
    public void ScriptsControlAnimationsTest()
    {
        var (game, _) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        var video = game.Exchange.Resolve<IVideoManager>();
        void Raise(IEvent e) => game.Exchange.Raise(e, null);

        Raise(new StartAnimEvent(3, 25, 24, 2, null)); // 39 pictures of 0.2 s
        Assert.Equal(0, Animation(game).FramesShown);
        Assert.Equal(1.0f, SoundTestGame.Measure(game, "play 5", 5), 0.1f);
        Assert.Equal(5, Animation(game).FramesShown);
        game.Run(3);
        Assert.Equal(5, Animation(game).FramesShown); // Stands still
        SoundTestGame.Measure(game, "play 40", 10);
        Assert.Equal(45, Animation(game).FramesShown); // Began again after the last one

        Assert.False(video.HidesMap);
        Assert.False(video.HidesStatusBar);
        Assert.True(video.IsMapFrozen);
        Assert.Equal(0, SoundTestGame.Measure(game, "update 100", 5)); // The map doesn't move behind it

        Raise(new StopAnimEvent());
        Assert.NotNull(Animation(game)); // Only the player stops
        Assert.Equal(0, SoundTestGame.Measure(game, "play 5", 5));

        Raise(new ShowPicEvent(Base.Picture.ScoutShip, 0, 0));
        Assert.Null(Animation(game));
        Assert.True(video.HidesMap);
        Assert.True(video.HidesPortraits);

        Raise(new FillScreenEvent(0));
        Assert.True(video.HidesMap);
        Assert.False(video.HidesPortraits);

        Raise(new StartAnimEvent(16, 0, 0, 3, null));
        Assert.True(video.HidesStatusBar); // 360 x 240, mode 3
        Raise(new ShowMapEvent());
        Assert.False(video.HidesMap || video.HidesPortraits || video.HidesStatusBar || video.IsMapFrozen);

        Raise(new StartAnimEvent(17, 0, 0, 1, 3)); // The same size, but this one stays above the status bar
        Assert.False(video.HidesStatusBar);
    }

    /// <summary>
    /// Three maps are read in the backpack. Their pictures were behind it and nobody could see them. On the map the windows are above the pictures
    /// </summary>
    [GameDataTheory]
    [InlineData(SceneId.World2D, false)]
    [InlineData(SceneId.Inventory, true)]
    public void PicturesOfThingsLieAboveTheBackpackTest(SceneId scene, bool isAbove)
    {
        var (game, _) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        game.Exchange.Raise(new SetSceneEvent(scene), null);
        game.Exchange.Raise(new ShowPicEvent(Base.Picture.ColouredPlateMap, 0, 0), null);

        var pictures = ConversationPlayer.Descendants((VideoManager)game.Exchange.Resolve<IVideoManager>()).ToList();
        Assert.Equal(isAbove ? 192 : null, pictures.OfType<ScreenPicture>().First().Place?.Bottom); // The windows leave the status bar free, and so do the pictures
        var layers = pictures.OfType<Sprite>().Select(x => x.Layer).ToList();
        Assert.Equal(2, layers.Count); // Black, and the picture on it
        Assert.True(layers[0] < layers[1]);
        Assert.All(layers, x => Assert.Equal(isAbove, x > DrawLayer.Interface));
        Assert.All(layers, x => Assert.True(x < DrawLayer.InterfaceOverlay));
    }

    /// <summary>
    /// Four landscapes have a picture of their own for fights at night, from 7 in the evening to 4 in the morning (Enter_Combat). The others
    /// look as by day. No picture gets the colours of another one: they were mixed with those of the night on the map, and the trees turned pink
    /// </summary>
    [GameDataTheory]
    [InlineData(Base.CombatBackground.Forest, 12, Base.Palette.ForestCombat, Base.CombatBackground.Forest)]
    [InlineData(Base.CombatBackground.Forest, 18, Base.Palette.ForestCombat, Base.CombatBackground.Forest)]
    [InlineData(Base.CombatBackground.Forest, 19, Base.Palette.ForestNightCombat, Base.CombatBackground.ForestNight)]
    [InlineData(Base.CombatBackground.Forest, 3, Base.Palette.ForestNightCombat, Base.CombatBackground.ForestNight)]
    [InlineData(Base.CombatBackground.Forest, 4, Base.Palette.ForestCombat, Base.CombatBackground.Forest)]
    [InlineData(Base.CombatBackground.Desert, 0, Base.Palette.DesertNightCombat, Base.CombatBackground.DesertNight)]
    [InlineData(Base.CombatBackground.Town, 0, Base.Palette.TownNightCombat, Base.CombatBackground.TownNight)]
    [InlineData(Base.CombatBackground.Town, 18, Base.Palette.TownCombat, Base.CombatBackground.Town)]
    [InlineData(Base.CombatBackground.Desert, 18, Base.Palette.DesertCombat, Base.CombatBackground.Desert)]
    [InlineData(Base.CombatBackground.Plains2, 0, Base.Palette.ForestNightCombat2, Base.CombatBackground.ForestNight2)]
    [InlineData(Base.CombatBackground.Plains, 0, Base.Palette.PlainsCombat, Base.CombatBackground.Plains)]
    [InlineData(Base.CombatBackground.Plains3, 0, Base.Palette.PlainsCombat3, Base.CombatBackground.Plains3)]
    public void FightsAtNightTest(Base.CombatBackground landscape, int hour, Base.Palette palette, Base.CombatBackground picture)
    {
        var (game, _) = SoundTestGame.Start("Map.215 161 71");
        game.Do(new SetTimeEvent { Time = game.State.Time.Date.AddDays(1).AddHours(hour).AddMinutes(30) });
        _ = game.Exchange.RaiseA(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, landscape), null);

        var palettes = game.Exchange.Resolve<IPaletteManager>(); // Every scene has its own
        Assert.Equal(SceneId.Combat, game.Scene);
        Assert.Equal(game.Assets.LoadPalette(palette).Id, palettes.Day.Id);
        Assert.Equal(0, palettes.Blend);
        var shown = ConversationPlayer.Descendants((Component)game.Exchange.Resolve<ISceneManager>().ActiveScene).OfType<Battle>().Single();
        Assert.Contains($"CombatBackground.{picture} @", string.Join("|", ConversationPlayer.Descendants(shown).Select(x => x.ToString())));
    }

    [GameDataFact]
    public void ColoursOfAnimationsTest()
    {
        var (game, _) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        var palettes = game.Exchange.Resolve<IPaletteManager>();
        uint[] Colours() => palettes.Day.Texture.GetLayerBuffer(0).GetRow(0).ToArray();
        var before = Colours();

        SoundTestGame.Measure(game, "play_anim Video.SmallExplosion 40 60 1 129", 3); // + 128: keeps the colours
        Assert.Equal(before, Colours());

        SoundTestGame.Measure(game, "play_anim Video.DreamShort 20 10 1 2", 20);
        var during = Colours();
        Assert.NotEqual(before[1..192], during[1..192]);
        Assert.Equal(before[192..], during[192..]); // Those of the interface
        Assert.Equal(before[0], during[0]);

        game.Exchange.Raise(new ShowMapEvent(), null);
        Assert.Equal(before, Colours());

        // A script that loads others itself is not overruled
        SoundTestGame.Measure(game, "play_anim Video.DreamShort 20 10 1 2", 20);
        game.Exchange.Raise(new LoadPaletteEvent(Base.Palette.Celtic2D), null);
        game.Exchange.Raise(new ShowMapEvent(), null);
        Assert.Equal((PaletteId)Base.Palette.Celtic2D, PaletteId.FromUInt32(palettes.Day.Id));
    }

    /// <summary>One event of the data shows an animation at a square of the map</summary>
    [GameDataFact]
    public void AnimationOfAnEventTest()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var e = Assert.Single(AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map)
            .Select(x => assets.LoadMap(x)).Where(x => x != null)
            .SelectMany(x => x.Events).Select(x => x.Event).OfType<PlayAnimationEvent>());
        Assert.Equal((true, true, -64, -128, 1, 0), (e.IsFromMap, e.IsRelative, e.PositionX, e.PositionY, e.Repeats, e.Mode));

        var script = (PlayAnimationEvent)Event.Parse("play_anim Video.SmallExplosion 143 45 1 129", out _);
        Assert.Equal((false, false, 143, 45, 1, 129), (script.IsFromMap, script.IsRelative, script.PositionX, script.PositionY, script.Repeats, script.Mode));
    }

    /// <summary>The film of the defeat keeps its colours and its music, although the fight and its scene disappear</summary>
    [GameDataFact]
    public void DefeatTest()
    {
        var (game, sound) = SoundTestGame.Start("Map.215 161 71");
        _ = game.Exchange.RaiseA(new EncounterEvent(Base.MonsterGroup.TwoSanddiver1, Base.CombatBackground.Desert), null);
        game.Run(1);
        Assert.Equal(SceneId.Combat, game.Scene);
        _ = game.Exchange.RaiseA(new EndCombatEvent(CombatResult.PartyKilled), null);
        game.Run(12); // The film lasts 10.1 s, its last picture stays behind the text

        Assert.Equal(SceneId.World2D, game.Scene);
        Assert.Equal("song 43", sound.Log.Last(x => x.StartsWith("song")));
        var flic = game.Exchange.Resolve<IAssetManager>().LoadVideo(Base.Video.GameOver).Play();
        for (int i = 0; i < flic.FrameCount; i++)
            flic.NextFrame();
        var colours = game.Exchange.Resolve<IPaletteManager>().Day.Texture.GetLayerBuffer(0).GetRow(0).ToArray();
        Assert.Equal(flic.Palette.Skip(1).Take(191), colours.Skip(1).Take(191));
    }
}
