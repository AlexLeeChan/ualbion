using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Config.Properties;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Input;
using UAlbion.Game.Settings;
using UAlbion.Game.Text;

namespace UAlbion.Game.Veldrid.Input;

public class CursorManager : GameServiceComponent<ICursorManager>, ICursorManager
{
    static readonly Vector2 ItemSpriteOffset = new(3, 3);
    static readonly StringAssetProperty Hotspot = new("Hotspot");
    public Vector2 Position { get; private set; }
    Vector2 _hotspot;
    BatchLease<SpriteKey, SpriteInfo> _cursorSprite;
    BatchLease<SpriteKey, SpriteInfo> _itemSprite;
    BatchLease<SpriteKey, SpriteInfo> _hotspotSprite;
    BatchLease<SpriteKey, SpriteInfo> _brokenSprite; // Lies above the thing, as in its slot
    PositionedSpriteBatch _itemAmountSprite;

    SpriteId _heldItemId = SpriteId.None;
    int _heldSubItem;
    int _heldItemFrames;
    int _heldItemCount;
    bool _heldItemCountUsesTenths;
    bool _isHeldItemBroken;

    (string Text, Vector2 Window) _lastAmount; // What the number beside the thing in the hand was built for
    bool _dirty = true;
    bool _showCursor = true;
    // bool _relative;
    int _frame;

    public SpriteId CursorId { get; private set; } = Base.CoreGfx.Cursor;
    public CursorManager()
    {
        On<PrepareFrameEvent>(_ => Render());
        On<IdleClockEvent>(_ => _frame++);
        On<GameWindowResizedEvent>(_ => SetCursor(CursorId));
        On<SetCursorEvent>(e => SetCursor(e.CursorId));
        On<ShowCursorEvent>(e => { _showCursor = e.Show; _dirty = true; });
        // On<SetRelativeMouseModeEvent>(e => _relative = e.Enabled);
        On<SetHeldItemCursorEvent>(e =>
        {
            _heldItemId = e.Sprite;
            _heldSubItem = e.SubItem;
            _heldItemCount = e.ItemCount;
            _heldItemCountUsesTenths = e.UseTenths;
            _heldItemFrames = e.FrameCount < 1 ? 1 : e.FrameCount;
            _isHeldItemBroken = e.IsBroken;
            _dirty = true;
        });

        On<MouseInputEvent>(e =>
        {
            Position = e.MousePosition;
            _dirty = true;
        });

        /* On<PreviewInputEvent>(e =>
        {
            if (_relative)
            {
                var windowState = Resolve<IGameWindow>();
                int posX = windowState.PixelWidth / 2;
                int posY = windowState.PixelHeight / 2;
                Position = new Vector2(posX, posY);
            }
            else Position = e.Snapshot.MousePosition;
            _dirty = true;
        }); */

        On<SetCursorPositionEvent>(e =>
        {
            Position = new Vector2(e.X, e.Y);
            _dirty = true;
        });
    }

    void SetCursor(SpriteId cursorId)
    {
        var window = Resolve<IGameWindow>();

        CursorId = cursorId;
        var hotspot = CursorHotspot.Parse(Assets.GetAssetProperty(cursorId, Hotspot)); // From whoever knows it. A mod with other pictures doesn't have to repeat it
        _hotspot = hotspot == null
            ? Vector2.Zero
            : window.GuiScale * new Vector2(hotspot.X, hotspot.Y);
        _dirty = true;
    }


    void Render()
    {
        var showHotspot = (ReadVar(V.User.Debug.DebugFlags) & DebugFlags.ShowCursorHotspot) != 0;
        if (showHotspot != (_hotspotSprite == null))
            _dirty = true;

        if (!_dirty)
            return;
        _dirty = false;

        var sm = Resolve<IBatchManager<SpriteKey, SpriteInfo>>();
        var window = Resolve<IGameWindow>();

        if (window.Size.X < 1 || window.Size.Y < 1)
            return;

        var position = new Vector3(window.PixelToNorm(Position - _hotspot), 1.0f);
        RenderCursor(Assets, sm, window, position);
        RenderItemInHandCursor(Assets, sm, window, position);
        RenderHotspot(sm, window, showHotspot);
    }

    void RenderHotspot(IBatchManager<SpriteKey, SpriteInfo> sm, IGameWindow gameWindow, bool showHotspot)
    {
        if(!showHotspot)
        {
            _hotspotSprite?.Dispose();
            _hotspotSprite = null;
            return;
        }

        var commonColors = Resolve<ICommonColors>();
        if (_hotspotSprite == null)
        {
            var key = new SpriteKey(commonColors.BorderTexture, SpriteSampler.Point, DrawLayer.MaxLayer, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest);
            _hotspotSprite = sm.Borrow(key, 1, this);
        }

        var position = new Vector3(gameWindow.PixelToNorm(Position), 0.0f);
        var size = gameWindow.UiToNormRelative(Vector2.One);

        bool lockWasTaken = false;
        var instances = _hotspotSprite.Lock(ref lockWasTaken);
        try
        {
            instances[0] = new SpriteInfo(SpriteFlags.TopLeft, position, size, commonColors.GetRegion(CommonColor.Yellow3));
        }
        finally { _hotspotSprite.Unlock(lockWasTaken); }
    }

    void RenderCursor(IAssetManager assets, IBatchManager<SpriteKey, SpriteInfo> sm, IGameWindow gameWindow, Vector3 position)
    {
        if (!_showCursor)
        {
            Release(ref _cursorSprite);
            Release(ref _itemSprite);
            Release(ref _brokenSprite);
            return;
        }

        var cursorTexture = assets.LoadTexture(CursorId);
        if (cursorTexture == null)
            return;

        if (cursorTexture != _cursorSprite?.Key.Texture)
        {
            _cursorSprite?.Dispose();
            var key = new SpriteKey(cursorTexture, SpriteSampler.Point, DrawLayer.Cursor, SpriteKeyFlags.NoDepthTest | SpriteKeyFlags.NoTransform);
            _cursorSprite = sm.Borrow(key, 1, this);
        }

        var size = gameWindow.UiToNormRelative(cursorTexture.LogicalSize());

        bool lockWasTaken = false;
        var instances = _cursorSprite.Lock(ref lockWasTaken);
        try
        {
            instances[0] = new SpriteInfo(SpriteFlags.TopLeft, position, size, _cursorSprite.Key.Texture.Regions[0]);
        }
        finally { _cursorSprite.Unlock(lockWasTaken); }
    }

    void RenderItemInHandCursor(IAssetManager assets, IBatchManager<SpriteKey, SpriteInfo> sm, IGameWindow gameWindow, Vector3 normPosition)
    {
        // Its size is a share of the window, so another window needs another one, whatever the number is
        var amount = (Text: _heldItemId.IsNone ? null : GetAmountText(), gameWindow.Size);
        if (_lastAmount != amount)
        {
            _lastAmount = amount;
            _itemAmountSprite?.Dispose();
            _itemAmountSprite = amount.Text == null
                ? null
                : Resolve<ITextManager>().BuildRenderable(new TextBlock(amount.Text), DrawLayer.MaxLayer, null, this);
        }

        ITexture texture = _heldItemId.IsNone ? null : assets.LoadTexture(_heldItemId);
        if (texture == null)
        {
            Release(ref _itemSprite);
            Release(ref _brokenSprite);
            return;
        }

        int subItem = _heldSubItem + _frame % _heldItemFrames;
        var subImage = texture.Regions[subItem];
        var itemPosition = normPosition + new Vector3(gameWindow.UiToNormRelative(ItemSpriteOffset.X, ItemSpriteOffset.Y), 0);
        Draw(ref _itemSprite, texture, subImage, DrawLayer.Cursor);
        if (_isHeldItemBroken && assets.LoadTexture((SpriteId)Base.CoreGfx.UiBroken) is { } broken)
            Draw(ref _brokenSprite, broken, broken.Regions[0], DrawLayer.MaxLayer);
        else
            Release(ref _brokenSprite);

        void Draw(ref BatchLease<SpriteKey, SpriteInfo> sprite, ITexture picture, Region region, DrawLayer layer)
        {
            if (picture != sprite?.Key.Texture)
            {
                sprite?.Dispose();
                sprite = sm.Borrow(new SpriteKey(picture, SpriteSampler.Point, layer, SpriteKeyFlags.NoDepthTest | SpriteKeyFlags.NoTransform), 1, this);
            }

            bool lockWasTaken = false;
            var instances = sprite.Lock(ref lockWasTaken);
            try
            {
                instances[0] = new SpriteInfo(SpriteFlags.TopLeft, itemPosition, gameWindow.UiToNormRelative(picture.LogicalSize(region)), region);
            }
            finally { sprite.Unlock(lockWasTaken); }
        }

        if (_itemAmountSprite != null)
            _itemAmountSprite.Position = normPosition + new Vector3(gameWindow.UiToNormRelative(texture.LogicalSize(subImage)), 0);
    }

    static void Release(ref BatchLease<SpriteKey, SpriteInfo> sprite)
    {
        sprite?.Dispose();
        sprite = null;
    }

    string GetAmountText()
    {
        if (_heldItemCount < 2)
            return null;

        return
            _heldItemCountUsesTenths
                ? $"{_heldItemCount / 10}.{_heldItemCount % 10}"
                : _heldItemCount.ToString(); // todo i18n: Will need updating if we want separators or non-Hindu-Arabic numerals.
    }
}
