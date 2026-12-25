using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Game.Gui;

namespace UAlbion.Game;

/// <summary>Keeps a sprite at its place on the screen of the original (360 x 240), whatever size the window has</summary>
public class ScreenPicture : Component
{
    readonly Sprite _sprite;
    readonly PictureSides _sides;
    Rectangle? _place;

    /// <param name="sprite">Without transformation, positioned by its top left corner</param>
    /// <param name="place">Null = the whole window</param>
    /// <param name="goesOn">Fading away beside it in a wide window, see <see cref="PictureSides"/></param>
    public ScreenPicture(Sprite sprite, Rectangle? place, bool goesOn = false)
    {
        System.ArgumentNullException.ThrowIfNull(sprite);
        _sprite = AttachChild(sprite);
        if (goesOn)
            _sides = AttachChild(new PictureSides(() => _sprite.Texture, sprite.Frame, sprite.Layer));

        _place = place;
        On<GameWindowResizedEvent>(_ => Update());
    }

    public Rectangle? Place
    {
        get => _place;
        set
        {
            _place = value;
            Update();
        }
    }

    /// <summary>An area of a colour of the interface</summary>
    public static Sprite BuildArea(ICommonColors colours, CommonColor colour, DrawLayer layer)
    {
        System.ArgumentNullException.ThrowIfNull(colours);
        var region = colours.GetRegion(colour);
        int index = 0;
        while (index < colours.BorderTexture.Regions.Count && colours.BorderTexture.Regions[index] != region)
            index++;

        return new Sprite(SpriteIdNone, layer, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.TopLeft, _ => colours.BorderTexture) { Frame = index };
    }

    static readonly Formats.Ids.SpriteId SpriteIdNone = Formats.Ids.SpriteId.None;

    protected override void Subscribed() => Update();

    void Update()
    {
        var window = TryResolve<IGameWindow>();
        if (window == null)
            return;

        if (_place is { } place)
        {
            var position = window.UiToNorm(new Vector2(place.X, place.Y));
            _sprite.Position = new Vector3(position, 0);
            _sprite.Size = window.UiToNormRelative(new Vector2(place.Width, place.Height));
            _sides?.Place(position, _sprite.Size);
        }
        else
        {
            _sprite.Position = new Vector3(-1, 1, 0);
            _sprite.Size = new Vector2(2, -2);
        }
    }
}
