using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Visual;

namespace UAlbion.Game;

/// <summary>
/// What is at the sides of a picture that has the shape of the original's screen, in a wider window. Stone and the places of fights go on up to the edges of the window
/// as in a mirror (see <see cref="Mirror"/>). A picture or a film shows something, and a mirror would add what isn't there, so it ends where it always did, but
/// softly: its own last pixels go to black. That needs something black behind it.
/// </summary>
/// <param name="layer">Above the picture</param>
public sealed class PictureSides(DrawLayer layer) : Component
{
    public const float FadeWidth = 22; // In pixels of the interface, about 100 of the window at 1920 x 1080
    const float StripWidth = 0.5f; // The same. With wider ones the steps can be seen on bright pictures
    static readonly SimpleTexture<uint> Black = new(null, "Black", 1, 1, [0xff000000], [new Region(0, 0, 1, 1, 1, 1, 0)]);

    BatchLease<SpriteKey, SpriteInfo> _strips;

    /// <summary>The same place to the left and to the right of one that is as wide as the screen of the original, turned over</summary>
    public static Rectangle[] Mirror(Rectangle place) => [new(place.X, place.Y, -place.Width, place.Height), new(place.X + 2 * place.Width, place.Y, -place.Width, place.Height)];

    /// <summary>Where the picture is, in the coordinates of the window from -1 to 1. Without room beside it nothing fades</summary>
    public void Place(Vector2 position, Vector2 size)
    {
        Release();
        float beside = MathF.Max(position.X + 1, 1 - position.X - size.X);
        if (!IsSubscribed || TryResolve<IGameWindow>() is not { PixelWidth: > 0, GuiScale: > 0 } window || beside * window.PixelWidth < 2 || size.X <= 0)
            return;

        float width = 2f * MathF.Max(1, MathF.Round(StripWidth * window.GuiScale)) / window.PixelWidth; // Whole pixels, or there would be lines between them
        int count = (int)MathF.Ceiling(2 * FadeWidth * window.GuiScale / window.PixelWidth / width);
        var key = new SpriteKey(Black, SpriteSampler.Point, layer, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest);
        _strips = Resolve<IBatchManager<SpriteKey, SpriteInfo>>().Borrow(key, 2 * count, this);
        bool lockWasTaken = false;
        var instances = _strips.Lock(ref lockWasTaken);
        try
        {
            for (int i = 0; i < count; i++)
            {
                float rest = 1 - (i + 0.5f) / count;
                var flags = SpriteFlags.TopLeft.SetOpacity(rest * rest * (3 - 2 * rest)); // Neither a line where it begins nor where it ends
                var stripSize = size with { X = width };
                instances[2 * i] = new SpriteInfo(flags, new Vector3(position.X + i * width, position.Y, 0), stripSize, Black.Regions[0]);
                instances[2 * i + 1] = new SpriteInfo(flags, new Vector3(position.X + size.X - (i + 1) * width, position.Y, 0), stripSize, Black.Regions[0]);
            }
        }
        finally { _strips.Unlock(lockWasTaken); }
    }

    protected override void Unsubscribed() => Release();
    void Release()
    {
        _strips?.Dispose();
        _strips = null;
    }
}
