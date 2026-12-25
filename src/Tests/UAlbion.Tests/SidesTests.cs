using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Status;
using UAlbion.Game.Scenes;
using UAlbion.Game.Tests;
using Xunit;

namespace UAlbion.Tests;

/// <summary>What is beside the screen of the original (3:2) when the window is wider: stone and fights go on up to its edges, pictures end softly</summary>
[Collection(GameDataCollection.Name)]
public class SidesTests
{
    readonly HeadlessGame _game = new(true);

    void Open(int width, int height) => ((GameWindow)_game.Exchange.Resolve<IGameWindow>()).ResizeWindow(width, height);
    void Raise(IEvent e) => _game.Exchange.Raise(e, null);

    /// <summary>The parts of a row of the window (-1 = lower edge, 1 = upper edge) that pictures of the interface cover, from the left (-1) to the right (1)</summary>
    List<(float From, float To, float Opacity)> Row(float y, Func<SpriteKey, bool> filter = null)
    {
        Raise(new LayoutEvent());
        Raise(new PrepareFrameEvent());
        var parts = new List<(float From, float To, float Opacity)>();
        foreach (var batch in _game.Exchange.AllSubscribers.Concat(ConversationPlayer.Descendants((IComponent)_game.Exchange.Resolve<IBatchManager<SpriteKey, SpriteInfo>>())).OfType<MockSpriteBatch<SpriteInfo>>().Distinct())
        {
            if ((batch.Key.Flags & SpriteKeyFlags.NoTransform) == 0 || filter?.Invoke(batch.Key) == false)
                continue;

            foreach (var x in batch.Instances)
            {
                float top = Math.Max(x.Position.Y, x.Position.Y + x.Size.Y), bottom = Math.Min(x.Position.Y, x.Position.Y + x.Size.Y);
                if (x.Size.X != 0 && y < top && y > bottom && x.Position.X < 1000)
                    parts.Add((Math.Min(x.Position.X, x.Position.X + x.Size.X), Math.Max(x.Position.X, x.Position.X + x.Size.X), (uint)x.Flags >> 24 == 0 ? 1 : ((uint)x.Flags >> 24) / 255f));
            }
        }

        return parts;
    }

    static void AssertCovered(List<(float From, float To, float Opacity)> parts, string what)
    {
        float x = -1;
        foreach (var part in parts.OrderBy(p => p.From))
        {
            if (part.From > x + 0.002f)
                break;
            x = Math.Max(x, part.To);
        }

        Assert.True(x >= 0.998f, $"{what}: covered up to {x}, {string.Join(' ', parts.OrderBy(p => p.From).Select(p => $"{p.From:f2}..{p.To:f2}").Take(20))}");
    }

    [GameDataTheory]
    [InlineData(1440, 960)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1080)]
    [InlineData(1920, 1009)]
    public void NothingIsLeftFreeBesideThePictures(int width, int height)
    {
        Open(width, height);
        Raise(new SetSceneEvent(SceneId.World2D));
        _game.Do("new_game Map.TorontoBegin 31 76");
        _game.Exchange.Attach(new StatusBar());
        _game.Run(0.2f);
        AssertCovered(Row(-0.7f), "status bar");
        Assert.All(Row(-0.7f), x => Assert.Equal(1, x.Opacity));

        Raise(new InventoryOpenEvent(Base.PartyMember.Tom));
        _game.Run(0.1f);
        AssertCovered(Row(0.5f), "inventory");
        Raise(new InventoryCloseEvent());

        Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon));
        _game.Run(1);
        AssertCovered(Row(0.8f), "fight");
        Raise(new EndCombatEvent(CombatResult.Victory));
        _game.Run(1);

        var menu = new ClassicMenuBackdrop();
        _game.Exchange.Attach(menu);
        AssertCovered(Row(-0.7f, x => x.RenderOrder == (DrawLayer)0x2F2), "status bar of the menu");
        Assert.Single(Row(0, x => x.RenderOrder == (DrawLayer)0x2F1)); // The picture isn't there a second time
        Assert.Equal(2 * width > 3 * height + 4, Row(0, x => x.RenderOrder == (DrawLayer)0x2F2).Count > 0);
        menu.Remove();
    }

    /// <summary>A picture that shows something ends where it always did, but softly: its own last pixels go to black, and nothing is invented beside it</summary>
    [GameDataTheory]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1080)]
    [InlineData(1920, 1009)]
    [InlineData(1440, 960, false)] // No room beside it
    [InlineData(1280, 1024, false)]
    public void PicturesEndSoftly(int width, int height, bool fades = true)
    {
        Open(width, height);
        var texture = new SimpleTexture<uint>(null, "picture", 360, 240, [new Region(0, 0, 360, 240, 360, 240, 0)]);
        var sprite = new Sprite(SpriteId.None, DrawLayer.InterfaceOverlay, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.TopLeft, _ => texture);
        _game.Exchange.Attach(new ScreenPicture(sprite, new Rectangle(0, 0, 360, 240), true));
        float left = sprite.Position.X, right = sprite.Position.X + sprite.Size.X;
        var picture = Assert.Single(Row(0, x => x.Texture == texture)); // Once and whole
        Assert.Equal((left, right, 1f), picture);

        var shade = Row(0, x => x.RenderOrder == DrawLayer.InterfaceOverlay + 1).OrderBy(x => x.From).ToList();
        if (!fades)
        {
            Assert.Empty(shade);
            return;
        }

        var window = _game.Exchange.Resolve<IGameWindow>();
        float pixel = 2f / window.PixelWidth;
        float wide = PictureSides.FadeWidth * window.GuiScale * pixel;
        int count = shade.Count / 2;
        Assert.Equal(2 * count, shade.Count);
        for (int i = 0; i < count; i++)
        {
            var (a, b) = (shade[i], shade[^(i + 1)]);
            Assert.Equal(a.Opacity, b.Opacity); // Both sides are alike
            Assert.Equal(a.From - left, right - b.To, pixel / 4);
            Assert.Equal(i == 0 ? left : shade[i - 1].To, a.From, pixel / 4); // Without a gap, from the edge on
            Assert.True(i == 0 || a.Opacity <= shade[i - 1].Opacity); // And lighter and lighter
        }

        Assert.InRange(shade[count - 1].To - left, wide - pixel, wide + 10 * pixel);
        Assert.True(shade[0].Opacity > 0.98f && shade[count - 1].Opacity < 0.02f, $"{shade[0].Opacity} {shade[count - 1].Opacity}");
    }

    /// <summary>Beside a picture that is only a part of the screen one sees the map, as before</summary>
    [GameDataFact]
    public void SmallPicturesStayAsTheyAre()
    {
        Open(1920, 1080);
        _game.Do("new_game Map.TorontoBegin 31 76");
        Raise(Event.Parse("show_pic 11 0 0", out _));
        Raise(new PrepareFrameEvent());
        var picture = Assert.Single(Row(0.5f, x => x.RenderOrder is >= (DrawLayer)0x2F0 and < DrawLayer.Interface));
        Assert.Equal(1, picture.Opacity);
    }
}
