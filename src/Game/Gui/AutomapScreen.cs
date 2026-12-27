using System;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;

namespace UAlbion.Game.Gui;

/// <summary>
/// The map of a dungeon on the whole screen above the status bar. It scrolls when the mouse is at the edge, faster the closer it is.
/// The status bar tells what the symbols mean, a click on one of the marked points takes the party there. A right click closes the map.
/// The keys scroll it as well, which the original doesn't know.
/// </summary>
public class AutomapScreen : Dialog
{
    const int EdgeSize = 16;
    const float ScrollsPerSecond = 60; // Measured in DOSBox, also on a faster machine. On a slow one half of it. The original scrolls once per picture
    const float KeySpeed = EdgeSize / 2f; // As the mouse in the middle of the edge zone. Twice of it, with Shift, is as fast as the mouse gets
    const float LongestStep = 0.05f; // In seconds. The original is slower when a picture takes long, it doesn't jump
    const float PicturesPerSecond = 10; // Our choice. The original takes the next one with every picture, up to 60 times per second

    static readonly Base.CoreGfx[] Cursors =
    [
        Base.CoreGfx.Cursor2dUpLeft, Base.CoreGfx.Cursor2dUp, Base.CoreGfx.Cursor2dUpRight,
        Base.CoreGfx.Cursor2dLeft, Base.CoreGfx.Cursor, Base.CoreGfx.Cursor2dRight,
        Base.CoreGfx.Cursor2dDownLeft, Base.CoreGfx.Cursor2dDown, Base.CoreGfx.Cursor2dDownRight
    ];

    SimpleTexture<uint> _texture;
    int _margin; // So many pixels more to the left and to the right than on the screen of the original
    BatchLease<SpriteKey, SpriteInfo> _sprite;
    AutomapPicture _map;
    Vector2? _mouse;
    Vector2 _scroll;
    Vector2 _keys; // Pressed for this picture
    Vector2? _restingMouse; // Somebody has scrolled with the keys, and it has stayed there since then
    (int, int, int)? _drawn;
    (AutomapSymbol, int, int) _described;
    int _cursor;
    float _time;

    public AutomapScreen() : base(DialogPositioning.TopLeft)
    {
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
        On<UiMouseMoveEvent>(e => _mouse = new Vector2(e.X, e.Y));
        On<ScrollMapEvent>(e => _keys += new Vector2(e.X, e.Y));
        On<ShowPartyOnMapEvent>(_ =>
        {
            if (_map == null || TryResolve<IAutomapper>() is not { } automapper)
                return;

            ShowParty(automapper);
            _restingMouse = _mouse;
        });
        On<UiLeftClickEvent>(e =>
        {
            e.Propagating = false;
            if (Hovered is (AutomapSymbol.GotoPoint, var x, var y))
                Resolve<IAutomapper>().Travel(x, y);
        });
        On<UiRightClickEvent>(e =>
        {
            e.Propagating = false;
            Raise(new ShowAutomapEvent());
        });
        On<BackendChangedEvent>(_ => Release());
        On<PicturesChangedEvent>(_ => _drawn = null);
        On<GameWindowResizedEvent>(_ =>
        {
            if (_map == null || TryResolve<IAutomapper>() is not { } automapper || GetMargin() == _margin)
                return;

            var middle = _scroll.X + ViewWidth / 2f;
            Fit(automapper);
            _scroll.X = _map.Clamp((int)(middle - ViewWidth / 2f), 0).X; // What was in the middle stays there, if there is enough beside it
        });
    }

    public override Vector2 GetSize() => new(AutomapPicture.ScreenWidth, AutomapPicture.ScreenHeight);

    protected override void Subscribed()
    {
        if (TryResolve<IAutomapper>() is not { } automapper)
            return;

        Raise(new LoadPaletteEvent(automapper.PaletteId));
        Fit(automapper);
        ShowParty(automapper);
        _keys = Vector2.Zero;
        _restingMouse = null;
        _mouse = null; // Known with the next picture. If it is at an edge the map scrolls at once, without a movement of the mouse, as in the original (Touched_Automap_object)
        _drawn = null;
        _described = default;
        _cursor = 4;
    }

    void ShowParty(IAutomapper automapper)
    {
        var (x, y) = automapper.PartyTile;
        var (left, top) = _map.CentreOn(x, y);
        _scroll = new Vector2(left, top);
    }

    int ViewWidth => AutomapPicture.ScreenWidth + 2 * _margin;
    int GetMargin() => TryResolve<IGameWindow>() is { PixelWidth: > 0 } window ? Math.Max(0, (int)MathF.Ceiling(-window.NormToUi(-1, 1).X)) : 0;

    void Fit(IAutomapper automapper)
    {
        Release();
        _margin = GetMargin();
        _map = automapper.Compose(ViewWidth);
        _drawn = null;
        var size = new Vector2(ViewWidth, AutomapPicture.ScreenHeight);
        if (_texture?.Width != ViewWidth)
            _texture = new SimpleTexture<uint>(new SpriteId(AssetType.AutomapGfx, 998), "Automap", (int)size.X, (int)size.Y, [new Region(Vector2.Zero, size, size, 0)]);
    }

    protected override void Unsubscribed()
    {
        Release();
        Raise(new HoverTextEvent(null));
    }

    void Release()
    {
        _sprite?.Dispose();
        _sprite = null;
    }

    (AutomapSymbol, int, int) Hovered =>
        _map != null && _mouse is { } mouse && Zone(mouse) == 4 ? _map.Find((int)(_scroll.X + _margin + mouse.X), (int)(_scroll.Y + mouse.Y)) : default;

    // 0 to 8 in rows, 4 = not at an edge
    int Zone(Vector2 mouse)
    {
        if (mouse.Y >= AutomapPicture.ScreenHeight)
            return 4;

        float x = mouse.X + _margin;
        int column = x < EdgeSize ? 0 : x < ViewWidth - EdgeSize ? 1 : 2;
        int row = mouse.Y < EdgeSize ? 0 : mouse.Y < AutomapPicture.ScreenHeight - EdgeSize ? 1 : 2;
        return row * 3 + column;
    }

    void Update(float seconds)
    {
        if (_map == null || TryResolve<IAutomapper>() is not { } automapper)
            return;

        if (_mouse is { } mouse)
        {
            int zone = Zone(mouse);
            if (zone != _cursor)
                Raise(new SetCursorEvent(Cursors[zone]));
            _cursor = zone;

            if (_restingMouse != mouse)
                _restingMouse = null;

            if (zone != 4 && _keys == Vector2.Zero && _restingMouse == null)
            {
                static float towards(float x, int size) => x < EdgeSize ? x - EdgeSize : MathF.Max(0, x - (size - EdgeSize));
                Scroll(new Vector2(
                    Math.Clamp(towards(mouse.X + _margin, ViewWidth), -EdgeSize, EdgeSize),
                    Math.Clamp(towards(mouse.Y, AutomapPicture.ScreenHeight), -EdgeSize, EdgeSize)), seconds);
            }
        }

        if (_keys != Vector2.Zero)
        {
            // Two keys for one direction are not faster, and a mouse that has been left at an edge doesn't pull the map back afterwards
            Scroll(Vector2.Clamp(_keys, new Vector2(-2), new Vector2(2)) * KeySpeed, seconds);
            _keys = Vector2.Zero;
            _restingMouse = _mouse;
        }

        var hovered = Hovered;
        if (hovered != _described)
        {
            _described = hovered;
            Raise(new HoverTextEvent(automapper.Describe(hovered.Item1, hovered.Item2, hovered.Item3)));
        }

        _time += seconds * PicturesPerSecond;
        var state = ((int)_scroll.X, (int)_scroll.Y, (int)_time);
        if (state == _drawn)
            return;

        _drawn = state;
        automapper.Draw(_map, _texture.MutablePixelData, _texture.Width, _texture.Height, (state.Item1, state.Item2), state.Item3);
    }

    void Scroll(Vector2 step, float seconds)
    {
        _scroll += step * ScrollsPerSecond * MathF.Min(seconds, LongestStep);
        var (x, y) = _map.Clamp((int)_scroll.X, (int)_scroll.Y);
        if (x != (int)_scroll.X) _scroll.X = x;
        if (y != (int)_scroll.Y) _scroll.Y = y;
    }

    public override int Selection(Rectangle extents, int order, SelectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _mouse = context.UiPosition; // With every picture, also when the mouse rests. A click comes before the news that it has moved
        if (context.UiPosition.Y < AutomapPicture.ScreenHeight) // It goes up to the edges of the window
            context.AddHit(order, this);

        return order;
    }

    public override int Render(Rectangle extents, int order, LayoutNode parent)
    {
        if (!IsSubscribed || _drawn == null)
            return order;

        _ = parent == null ? null : new LayoutNode(parent, this, extents, order);
        if (_sprite == null || _sprite.Key.RenderOrder != (DrawLayer)order)
        {
            Release();
            var key = new SpriteKey(_texture, SpriteSampler.Point, (DrawLayer)order, SpriteKeyFlags.NoDepthTest | SpriteKeyFlags.NoTransform);
            _sprite = Resolve<IBatchManager<SpriteKey, SpriteInfo>>().Borrow(key, 1, this);
        }

        var window = Resolve<IGameWindow>();
        bool lockWasTaken = false;
        var instances = _sprite.Lock(ref lockWasTaken);
        try
        {
            instances[0] = new SpriteInfo(
                SpriteFlags.TopLeft,
                new Vector3(window.UiToNorm(extents.X - _margin, extents.Y), 0),
                window.UiToNormRelative(ViewWidth, extents.Height),
                _texture.Regions[0]);
        }
        finally { _sprite.Unlock(lockWasTaken); }

        return order;
    }
}
