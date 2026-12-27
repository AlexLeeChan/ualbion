using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Textures;
using UAlbion.Core.Visual;
using UAlbion.Game.Entities;

namespace UAlbion.Game.Gui.Controls;

public class RepeatedBackground : UiElement
{
    PositionedSpriteBatch _sprite;
    (int Width, int Height, Vector2 Window) _last; // What the picture was built for, see DialogFrame

    public RepeatedBackground(IUiElement child)
    {
        On<Core.Events.PicturesChangedEvent>(_ =>
        {
            _sprite?.Dispose();
            _sprite = null;
        });
        AttachChild(child);
    }

    protected override void Unsubscribed()
    {
        _sprite?.Dispose();
        _sprite = null;
    }

    void Rebuild(int width, int height, DrawLayer order)
    {
        var shadowSubImage = new Region(Vector2.Zero, Vector2.Zero, Vector2.One, 0);
        var window = Resolve<IGameWindow>();
        var sm = Resolve<IBatchManager<SpriteKey, SpriteInfo>>();

        if (_last == (width, height, window.Size) && _sprite?.RenderOrder == order)
            return;
        _last = (width, height, window.Size);

        var multi = new CompositedTexture(AssetId.None, $"Background {width}x{height}", Assets.LoadPalette(Base.Palette.Inventory));

        // Background
        var background = Assets.LoadTexture(Base.CoreGfx.UiBackground);
        multi.AddTexture(1, background, 0, 0, 0, true, width, height);

        var subImage = multi.Regions[multi.GetSubImageAtTime(1, 0, false)];
        var size = multi.LogicalSize(subImage);
        var normalisedSize = window.UiToNormRelative(size);

        var key = new SpriteKey(multi, SpriteSampler.Point, order, SpriteKeyFlags.NoTransform);
        _sprite?.Dispose();

        var lease = sm.Borrow(key, 2, this);
        var flags = SpriteFlags.None.SetOpacity(0.5f);

        var shadowPosition = new Vector3(window.UiToNormRelative(10, 10), 0);
        var shadowSize = window.UiToNormRelative(size - new Vector2(10, 10));

        bool lockWasTaken = false;
        var instances = lease.Lock(ref lockWasTaken);
        try
        {
            instances[0] = new SpriteInfo(SpriteFlags.TopLeft | flags, shadowPosition, shadowSize, shadowSubImage); // Drop shadow
            instances[1] = new SpriteInfo(SpriteFlags.TopLeft, Vector3.Zero, normalisedSize, subImage); // DialogFrame
        }
        finally { lease.Unlock(lockWasTaken); }

        _sprite = new PositionedSpriteBatch(lease, normalisedSize);
    }

    public override int Render(Rectangle extents, int order, LayoutNode parent)
    {
        Rebuild(extents.Width, extents.Height, (DrawLayer)order);

        var window = Resolve<IGameWindow>();
        _sprite.Position = new Vector3(window.UiToNorm(extents.X, extents.Y), 0);

        return base.Render(extents, order, parent);
    }

    public override int Selection(Rectangle extents, int order, SelectionContext context)
    {
        Rebuild(extents.Width, extents.Height, _sprite?.RenderOrder ?? (DrawLayer)order);
        return base.Selection(extents, order, context);
    }
}
