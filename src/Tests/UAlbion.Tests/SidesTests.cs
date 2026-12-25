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

/// <summary>What is beside the screen of the original (3:2) when the window is wider: the pictures go on up to its edges</summary>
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
        Assert.NotEmpty(Row(0, x => x.RenderOrder == (DrawLayer)0x2F1));
        menu.Remove();
    }

    /// <summary>A picture that shows something fades away beside itself, the farther the darker, and is as in a mirror</summary>
    [GameDataTheory]
    [InlineData(1920, 1080, 75)] // 33 pixels of the original on each side, in strips of 2 pixels of the window
    [InlineData(2560, 1080, 235)]
    [InlineData(1440, 960, 0)]
    [InlineData(1280, 1024, 0)]
    public void PicturesFadeAwayBesideThemselves(int width, int height, int strips)
    {
        Open(width, height);
        var texture = new SimpleTexture<uint>(null, "picture", 360, 240, [new Region(0, 0, 360, 240, 360, 240, 0)]);
        var sprite = new Sprite(SpriteId.None, DrawLayer.InterfaceOverlay, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.TopLeft, _ => texture);
        _game.Exchange.Attach(new ScreenPicture(sprite, new Rectangle(0, 0, 360, 240), true));
        var parts = Row(0, x => x.Texture == texture);
        AssertCovered(parts, "picture");
        var faded = parts.Where(x => x.Opacity < 1).OrderBy(x => x.From).ToList();
        Assert.Equal(2 * strips, faded.Count);
        var left = faded.Take(strips).Select(x => x.Opacity).ToList();
        Assert.Equal(left.Order(), left);
        Assert.True(strips == 0 || left[^1] > 0.95f && left[0] < 0.12f);
        Assert.Equal(left, faded.Skip(strips).Select(x => x.Opacity).Reverse().ToList());
        Assert.All(left, x => Assert.InRange(x, 0.07f, 0.999f));

        // The first pixel beside the edge is the last one before it
        var batch = ConversationPlayer.Descendants((IComponent)_game.Exchange.Resolve<IBatchManager<SpriteKey, SpriteInfo>>()).OfType<MockSpriteBatch<SpriteInfo>>().Single(x => x.Key.Texture == texture);
        foreach (var x in batch.Instances.ToArray().Where(x => x.Size.X < 0))
        {
            float edge = x.Position.X <= 0 ? sprite.Position.X : sprite.Position.X + sprite.Size.X; // Turned over there
            float seen = (edge - x.Position.X + edge - sprite.Position.X) / sprite.Size.X; // What is as far on the other side
            Assert.Equal(seen, x.TexPosition.X, 0.002f);
        }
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
