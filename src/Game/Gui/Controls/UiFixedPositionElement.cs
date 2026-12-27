using System;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Gui.Controls;

public class UiFixedPositionElement : UiElement
{
    readonly SpriteId _id;
    readonly Rectangle _extents;
    readonly DrawLayer _layer;
    readonly SpriteKeyFlags _extraKeyFlags;
    readonly bool _goesOn;
    BatchLease<SpriteKey, SpriteInfo> _sprite;

    public UiFixedPositionElement(SpriteId id, Rectangle extents) : this(id, extents, DrawLayer.Interface) { }

    /// <param name="goesOn">Also beside the screen of the original, see <see cref="PictureSides"/></param>
    public UiFixedPositionElement(SpriteId id, Rectangle extents, DrawLayer layer, SpriteKeyFlags extraKeyFlags = 0, bool goesOn = false)
    {
        On<BackendChangedEvent>(_ => Rebuild());
        On<PicturesChangedEvent>(_ =>
        {
            Unsubscribed();
            Subscribed();
        });
        On<GameWindowResizedEvent>(_ => Rebuild());
        _id = id;
        _extents = extents;
        _layer = layer;
        _extraKeyFlags = extraKeyFlags;
        _goesOn = goesOn;
    }

    public override string ToString() => $"{_id} @ {_extents}";
    public override Vector2 GetSize() => new(_extents.Width, _extents.Height);

    protected override void Subscribed()
    {
        if (_sprite == null)
        {
            var sm = Resolve<IBatchManager<SpriteKey, SpriteInfo>>();
            var texture = _id.IsNone ? null : Assets.LoadTexture(_id);
            if (texture == null)
            {
                // Missing/None texture: render nothing rather than crash — e.g. combat on
                // a map with no CombatBackgroundId set.
                Warn($"UiFixedPositionElement: no texture for {_id}");
                return;
            }
            Info($"UiFixedPositionElement: {_id} loaded {texture.Width}x{texture.Height} ({texture.GetType().Name})");
            var key = new SpriteKey(texture, SpriteSampler.Point, _layer, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest | _extraKeyFlags);
            _sprite = sm.Borrow(key, _goesOn ? 3 : 1, this);
        }

        Rebuild();
    }

    protected override void Unsubscribed()
    {
        _sprite?.Dispose();
        _sprite = null;
    }

    void Rebuild()
    {
        if (_sprite == null)
            return;

        var window = Resolve<IGameWindow>();
        Rectangle[] places = _goesOn ? [_extents, .. PictureSides.Mirror(_extents)] : [_extents];
        bool lockWasTaken = false;
        var instances = _sprite.Lock(ref lockWasTaken);
        try
        {
            for (int i = 0; i < places.Length; i++)
                instances[i] = new SpriteInfo(SpriteFlags.TopLeft, new Vector3(window.UiToNorm(places[i].X, places[i].Y), 0), window.UiToNormRelative(places[i].Width, places[i].Height), _sprite.Key.Texture.Regions[0]);
        }
        finally { _sprite.Unlock(lockWasTaken); }
    }

    public override int Selection(Rectangle extents, int order, SelectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (extents.Contains((int)context.UiPosition.X, (int)context.UiPosition.Y))
            context.AddHit(order, this);
        return order;
    }
}
