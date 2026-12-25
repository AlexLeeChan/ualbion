using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Visual;

namespace UAlbion.Game;

/// <summary>
/// What is beside a picture that has the shape of the original's screen, in a wider window. There is one rule: the picture goes on as in a mirror. Stone and the
/// places of fights do so as they are (see <see cref="Mirror"/>). A picture or a film shows something, and nobody shall look beside it, so there it fades away
/// towards the edges of the window. That needs something black behind it.
/// </summary>
/// <param name="load">The picture, null as long as there is none</param>
public sealed class PictureSides(Func<ITexture> load, int regionNumber, DrawLayer layer) : Component
{
    const float StripWidth = 0.5f; // In pixels of the interface. With wider ones the steps can be seen on bright pictures
    const float Farthest = 0.08f; // So much is still seen of it at the edge of the window

    BatchLease<SpriteKey, SpriteInfo> _strips;

    /// <summary>The same place to the left and to the right of one that is as wide as the screen of the original, turned over</summary>
    public static Rectangle[] Mirror(Rectangle place) => [new(place.X, place.Y, -place.Width, place.Height), new(place.X + 2 * place.Width, place.Y, -place.Width, place.Height)];

    /// <summary>Where the picture itself is, in the coordinates of the window from -1 to 1</summary>
    public void Place(Vector2 position, Vector2 size)
    {
        Release();
        float left = position.X + 1, right = 1 - position.X - size.X;
        if (!IsSubscribed || TryResolve<IGameWindow>() is not { PixelWidth: > 0 } window || MathF.Max(left, right) * window.PixelWidth < 2 || size.X <= 0 || load() is not { } texture)
            return;

        float width = 2f * MathF.Max(1, MathF.Round(StripWidth * window.GuiScale)) / window.PixelWidth; // Whole pixels, or there would be lines between them
        int Count(float margin) => margin <= 0 ? 0 : (int)MathF.Ceiling(MathF.Min(margin, size.X) / width);
        var (leftCount, rightCount) = (Count(left), Count(right));
        var key = new SpriteKey(texture, SpriteSampler.Point, layer, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest);
        _strips = Resolve<IBatchManager<SpriteKey, SpriteInfo>>().Borrow(key, leftCount + rightCount, this);
        var region = texture.Regions[regionNumber];
        bool lockWasTaken = false;
        var instances = _strips.Lock(ref lockWasTaken);
        try
        {
            for (int i = 0; i < leftCount + rightCount; i++)
            {
                bool isLeft = i < leftCount;
                float margin = isLeft ? left : right;
                float near = (isLeft ? i : i - leftCount) * width, far = MathF.Min(near + width, MathF.Min(margin, size.X));
                float x = isLeft ? position.X - near : position.X + size.X + far; // To the left from there
                float from = isLeft ? near / size.X : 1 - far / size.X;
                var part = new Region(region.Offset + new Vector2(from * region.Size.X, 0), region.Size with { X = (far - near) / size.X * region.Size.X }, new Vector2(texture.Width, texture.Height), region.Layer);
                float rest = 1 - (near + far) / 2 / margin;
                float opacity = Farthest + (1 - Farthest) * rest * MathF.Sqrt(rest); // No line where the picture ends, and soon dark
                instances[i] = new SpriteInfo(SpriteFlags.TopLeft.SetOpacity(opacity), new Vector3(x, position.Y, 0), size with { X = near - far }, part);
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
