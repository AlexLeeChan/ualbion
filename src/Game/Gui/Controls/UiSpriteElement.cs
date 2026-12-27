using System;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;

namespace UAlbion.Game.Gui.Controls;

public class UiSpriteElement : UiElement
{
    SpriteId _id;
    BatchLease<SpriteKey, SpriteInfo> _sprite;
    Vector3 _lastPosition;
    Vector2 _lastSize;
    Vector2 _size;
    int _subId;
    SpriteFlags _flags;
    CommonColor? _silhouette;
    bool _dirty = true;

    public UiSpriteElement(SpriteId id)
    {
        On<BackendChangedEvent>(_ => _dirty = true);
        On<PicturesChangedEvent>(_ => _dirty = true);
        On<LanguageChangedEvent>(_ => _dirty = true); // It may have letters
        Id = id;
    }

    protected override void Subscribed() => _dirty = true;

    protected override void Unsubscribed()
    {
        _sprite?.Dispose();
        _sprite = null;
    }

    public SpriteId Id
    {
        get => _id;
        set
        {
            if (_id == value) return;
            _id = value;
            _dirty = true;
        }
    }

    public int SubId { get => _subId; set { if (_subId == value) return; _subId = value; _dirty = true; } }
    public SpriteFlags Flags { get => _flags; set { if (_flags == value) return; _flags = value; _dirty = true; } }

    /// <summary>Also beside the screen of the original, see <see cref="PictureSides"/></summary>
    public bool GoesOn { get; init; }

    /// <summary>Only the shape of the picture is drawn, in this colour</summary>
    public CommonColor? Silhouette { get => _silhouette; set { if (_silhouette == value) return; _silhouette = value; _dirty = true; } }

    public override string ToString() => $"UiSpriteElem {_id}";
    public override Vector2 GetSize()
    {
        UpdateSize();
        return _size;
    }

    public override int Selection(Rectangle extents, int order, SelectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (extents.Contains((int)context.UiPosition.X, (int)context.UiPosition.Y))
            context.AddHit(order, this);
        return order;
    }

    public override int Render(Rectangle extents, int order, LayoutNode parent)
    {
        if (!IsSubscribed)
            return order;

        _ = parent == null ? null : new LayoutNode(parent, this, extents, order);
        var newOrder = _sprite?.Key.RenderOrder;
        if (newOrder.HasValue && newOrder.Value != (DrawLayer)order)
            _dirty = true;

        UpdateSprite((DrawLayer)order);

        if (_sprite == null)
        {
            _dirty = false;
            return order;
        }

        var window = Resolve<IGameWindow>();
        var position = new Vector3(window.UiToNorm(extents.X, extents.Y), 0);
        var size = window.UiToNormRelative(extents.Width, extents.Height);

        if (!_dirty && _lastPosition == position && _lastSize == size)
            return order;

        _lastPosition = position;
        _lastSize = size;
        _dirty = false;

        bool lockWasTaken = false;
        var instances = _sprite.Lock(ref lockWasTaken);
        try
        {
            // The "gradient pixels" effect (big inventory portrait) shades every texel as a box to dress up
            // low-res art; on an upscaled texture it only draws a fine grid, so it is dropped there.
            var flags = TextureScale.Get(_sprite.Key.Texture) > 1 ? _flags & ~SpriteFlags.GradientPixels : _flags;
            instances[0] = new SpriteInfo(SpriteFlags.TopLeft | flags, position, size, _sprite.Key.Texture.Regions[_subId]);
            if (GoesOn)
            {
                var sides = PictureSides.Mirror(extents);
                for (int i = 0; i < sides.Length; i++)
                    instances[i + 1] = new SpriteInfo(SpriteFlags.TopLeft | flags, new Vector3(window.UiToNorm(sides[i].X, sides[i].Y), 0), window.UiToNormRelative(sides[i].Width, sides[i].Height), _sprite.Key.Texture.Regions[_subId]);
            }
        }
        finally { _sprite.Unlock(lockWasTaken); }

        return order;
    }

    void UpdateSize()
    {
        if (Exchange == null || !_dirty)
            return;

        if (_id.IsNone)
        {
            _size = Vector2.One;
        }
        else
        {
            var texture = Assets.LoadTexture(_id);
            _size = texture == null ? Vector2.One : texture.LogicalSize();
        }
    }

    void UpdateSprite(DrawLayer order)
    {
        if (Exchange == null || !_dirty)
            return;

        var sm = Resolve<IBatchManager<SpriteKey, SpriteInfo>>();

        _sprite?.Dispose();
        _sprite = null;

        if (_id.IsNone)
        {
            _size = Vector2.One;
        }
        else
        {
            var texture = Assets.LoadTexture(_id);
            if (texture == null)
                return;
            _size = texture.LogicalSize();
            if (_silhouette is { } color)
                texture = Silhouettes.Get(texture, color);

            var key = new SpriteKey(texture, SpriteSampler.Point, order, SpriteKeyFlags.NoDepthTest | SpriteKeyFlags.NoTransform);
            _sprite = sm.Borrow(key, GoesOn ? 3 : 1, this);
        }
    }
}
