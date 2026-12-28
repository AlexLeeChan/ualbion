using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities;

/// <summary>
/// The party is in the middle of what can be seen of the map above the status bar (Calculate_2D_camera_target_position): 16 pixels to the right
/// of its square and 8 above the lowest row of it. Nothing beyond the edges of the map is seen, as long as it is large enough (Init_scroll).
/// The first row and the first column of our maps are made up, so the corner of the original is at (1,1) here.
/// Per picture of the original (3/60 s) it goes an eighth of the way that is left, rounded up to whole pixels (Draw_2D_map). It moves together with
/// everybody on the map, so it stands still during texts and fades. A script may lock it on its way: then it only goes on to where the party was
/// in the last picture, and only while there are pictures.
/// Scripts move the camera by pixels, see <see cref="SceneCameraMoveEvent"/>, <see cref="SceneCameraJumpEvent"/> and <see cref="SceneViewEvent"/>.
/// </summary>
public class CameraMotion2D : ServiceComponent<IMapView>, IMapView
{
    const int StatusBarHeight = 48;
    const int TicksPerPicture = 3;
    const float TicksPerSecond = 60;
    const int LongestGlide = 8; // Pixels in a picture. Scenes that move the camera farther at once mean a jump
    static readonly Vector2 View = new(360, 192); // Of the original

    readonly ICamera _camera;
    Vector3 _position; // What is in the middle above the status bar
    Vector3 _velocity;
    bool _locked;
    Vector2? _target; // Where the party was in the picture before. Null = has arrived
    Vector2 _step; // For each tick of a picture
    int _tick;
    Vector2 _glide; // What is left of the way on which a scene sends the camera
    int _glideTicks;
    float _pause; // Seconds
    // Where the camera of the original would be. Near the edges of a map it isn't in the same place, as it sees less
    Vector2 _original;
    Vector2? _originalTarget;
    Vector2 _originalStep;
    float? _chosenMagnification; // Set while a scene has the view of the original
    (MapSize, int, int) _mapSize; // What the magnification was chosen for. After that the player can change it with the keys

    public CameraMotion2D(ICamera camera)
    {
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));

        On<EngineUpdateEvent>(Update);
        After<FastClockEvent>(_ => Tick()); // After the party has taken its step
        On<GameUpdateEvent>(e => // Scripts count in whole pictures
        {
            BeginPicture();
            if (_glideTicks == TicksPerPicture && e.Cycles == 2) // One order for both of them. A longer time means that the way is at its end
                _glideTicks *= e.Cycles;
        });
        On<PauseEvent>(e => _pause = e.Length / TicksPerSecond);
        On<ShowMapEvent>(_ => // Draws a picture
        {
            BeginPicture();
            for (int i = 0; i < TicksPerPicture; i++)
                Tick();
        });
        On<PartyJumpEvent>(e => // Takes the camera along, even if it is locked (Initialize_2D_position)
        {
            _glideTicks = 0;
            if (TryResolve<IMapManager>()?.Current is { } map)
                MoveTo(GetPosition(map, new Vector3(e.X, e.Y, 0)), GetPosition(map, new Vector3(e.X, e.Y, 0), View));
        });
        On<BeginFrameEvent>(_ => _velocity = Vector3.Zero);
        On<CameraLockEvent>(_ => _locked = true);
        On<CameraUnlockEvent>(_ => { FinishGlide(); _locked = false; });
        // Map scripts (e.g. ShuttleCrashed_166) often camera_lock for a cutscene and then change
        // map without unlocking; the original engine resumes following the party on map load.
        On<MapInitEvent>(_ => { (_locked, _pause) = (false, 0); EndSceneView(); });
        On<ScriptEndedEvent>(_ => EndSceneView());
        On<SceneViewEvent>(_ => BeginSceneView());
        On<SceneCameraJumpEvent>(e =>
        {
            _glideTicks = 0;
            MoveTo(new Vector2(e.X, e.Y) + GetCorner() + View / 2, new Vector2(e.X, e.Y) + GetCorner() + View / 2);
        });
        On<SceneCameraMoveEvent>(e => MoveInScene(new Vector2(e.X, e.Y)));

        On<CameraJumpEvent>(e =>
        {
            var map = TryResolve<IMapManager>()?.Current;
            _position = map == null
                ? new Vector3(e.X, e.Y, e.Z ?? _camera.Position.Z)
                : new Vector3(GetPosition(map, new Vector3(e.X, e.Y, 0)), e.Z ?? map.BaseCameraHeight);
            _original = map == null ? new Vector2(_position.X, _position.Y) : GetPosition(map, new Vector3(e.X, e.Y, 0), View);

            _glideTicks = 0;
            Stop();
            Place(map);
        });

        On<CameraMoveEvent>(e =>
        {
            var map = TryResolve<IMapManager>()?.Current;
            if (map == null)
                _velocity += new Vector3(e.X, e.Y, e.Z ?? 0);
            else
                _velocity += new Vector3(e.X * map.TileSize.X, e.Y * map.TileSize.Y, e.Z ?? 0);
        });
    }

    Vector3 Offset => new(ReadVar(V.Game.Visual.Camera2D.TileOffsetX), ReadVar(V.Game.Visual.Camera2D.TileOffsetY), 0);

    void MoveTo(Vector2 position, Vector2 original)
    {
        _original = original;
        _position = new Vector3(position, _position.Z);
        Stop();
        Place(TryResolve<IMapManager>()?.Current);
    }

    /// <summary>
    /// The original moves everything in the same moment, twenty times a second. Here the people go on with each tick in between, so the camera has
    /// to go with them: a ship would tremble in the middle of the picture otherwise. After a picture it is where it is in the original
    /// </summary>
    void MoveInScene(Vector2 way)
    {
        FinishGlide();
        if (Math.Abs(way.X) > LongestGlide || Math.Abs(way.Y) > LongestGlide || TryResolve<IVideoManager>() is { IsMapFrozen: true }) // Then no time passes
        {
            MoveTo(new Vector2(_position.X, _position.Y) + way, _original + way);
            return;
        }

        Stop();
        _original += way;
        (_glide, _glideTicks) = (way, TicksPerPicture);
    }

    void Glide(int ticks)
    {
        var step = _glide * ticks / _glideTicks;
        _position += new Vector3(step, 0);
        _glide -= step;
        _glideTicks -= ticks;
        if (_glideTicks == 0)
            _position = new Vector3(MathF.Round(_position.X, 2), MathF.Round(_position.Y, 2), _position.Z);
    }

    void FinishGlide()
    {
        if (_glideTicks > 0)
            Glide(_glideTicks);
    }

    void Stop() => (_target, _step, _originalTarget, _originalStep) = (null, Vector2.Zero, null, Vector2.Zero);

    void BeginPicture()
    {
        _tick = 0;
        if (!_locked && GetPartyPosition() is { } position)
            (_target, _originalTarget) = (position, GetPartyPosition(View));
    }

    void Tick()
    {
        if (_tick == 0 && _target is { } target)
        {
            var way = target - new Vector2(_position.X, _position.Y) - (_glideTicks > 0 ? _glide : Vector2.Zero); // From where the scene wants it
            _step = new Vector2(GetStep(way.X), GetStep(way.Y)) / TicksPerPicture;
        }

        if (_tick == 0 && _originalTarget is { } originalTarget)
        {
            var way = originalTarget - _original;
            _originalStep = new Vector2(GetStep(way.X), GetStep(way.Y)) / TicksPerPicture;
        }

        if (_glideTicks > 0)
            Glide(1);

        _position += new Vector3(_step, 0);
        _original += _originalStep;
        if (++_tick < TicksPerPicture)
            return;

        _position = new Vector3(MathF.Round(_position.X, 2), MathF.Round(_position.Y, 2), _position.Z); // Thirds don't add up
        _original = new Vector2(MathF.Round(_original.X, 2), MathF.Round(_original.Y, 2));
        BeginPicture();
    }

    /// <summary>In whole pixels, but not farther than the way</summary>
    static float GetStep(float way) => Math.Sign(way) * MathF.Min(MathF.Ceiling(Math.Abs(way) / 8), Math.Abs(way));

    void BeginSceneView()
    {
        var before = GetPartyPosition(); // Near the edges it depends on how much of the map is seen
        var window = Resolve<IGameWindow>();
        _chosenMagnification ??= _camera.Magnification / window.Oversampling;
        Raise(new CameraMagnificationEvent((float)Math.Max(1, window.GuiScale) / window.Oversampling));
        if (!_locked && before is { } old && GetPartyPosition() is { } position)
            MoveTo(new Vector2(_position.X, _position.Y) + position - old, _original);
    }

    /// <summary>When the setting or the window is another one now</summary>
    void UpdateMapSize()
    {
        var window = Resolve<IGameWindow>();
        var size = (MapSizes.Read(ReadVar(V.User.Gameplay.MapSize)), window.GuiScale, window.Oversampling);
        if (size == _mapSize || window.GuiScale <= 0)
            return;

        _mapSize = size;
        float magnification = MapSizes.GetMagnification(size.Item1, size.GuiScale, size.Oversampling);
        if (_chosenMagnification != null) // After the scene
        {
            _chosenMagnification = magnification;
            Raise(new CameraMagnificationEvent((float)window.GuiScale / window.Oversampling));
            return;
        }

        var before = GetPartyPosition();
        Raise(new CameraMagnificationEvent(magnification));
        if (!_locked && before is { } old && GetPartyPosition() is { } position)
            MoveTo(new Vector2(_position.X, _position.Y) + position - old, _original);
    }

    void EndSceneView()
    {
        if (_chosenMagnification is not { } magnification)
            return;

        _chosenMagnification = null;
        Raise(new CameraMagnificationEvent(magnification));
    }

    /// <param name="visible">How much of the map is seen. If it isn't given, what our window shows</param>
    Vector2? GetPartyPosition(Vector2? visible = null)
    {
        var map = TryResolve<IMapManager>()?.Current;
        var party = TryResolve<IParty>();
        if (map == null || party == null || !party.StatusBarOrder.Any() || party.Leader == null)
            return null;

        return GetPosition(map, party.Leader.GetPosition(), visible);
    }

    Vector2 GetPosition(IMap map, Vector3 tile, Vector2? visible = null)
    {
        var position = (tile + Offset) * map.TileSize;
        return Vector2.Max(new Vector2(position.X, position.Y), GetCorner() + (visible ?? GetVisibleSize()) / 2); // The camera itself stops there too, and scripts go on from there
    }

    static Vector2 GetCorner(IMap map) => map == null ? Vector2.Zero : new Vector2(map.TileSize.X, map.TileSize.Y);
    Vector2 GetCorner() => GetCorner(TryResolve<IMapManager>()?.Current);

    /// <summary>In pixels of the map, without what is behind the status bar. Scenes ignore what a wider window shows more</summary>
    Vector2 GetVisibleSize()
    {
        return _chosenMagnification != null ? View : GetWindowSize();
    }

    Vector2 GetWindowSize() =>
        TryResolve<IGameWindow>() is not { } window || window.Size.X <= 0 || _camera.Magnification <= 0
            ? View
            : (window.Size - new Vector2(0, StatusBarHeight * window.GuiScale)) / _camera.Magnification;

    public MapArea Visible => Around(new Vector2(_position.X, _position.Y), GetVisibleSize(), GetWindowSize());
    public MapArea Original => Around(_original, View, View);

    MapArea Around(Vector2 middle, Vector2 kept, Vector2 size)
    {
        if (TryResolve<IMapManager>()?.Current is { MapData: { } data } map)
            middle = KeepInside(middle, kept, GetCorner(map), new Vector2(data.Width * map.TileSize.X, data.Height * map.TileSize.Y));

        return new MapArea(middle - size / 2, middle + size / 2);
    }

    /// <summary>The nearest place from which nothing beyond the edges is seen</summary>
    public static Vector2 KeepInside(Vector2 position, Vector2 visible, Vector2 corner, Vector2 end)
    {
        return new Vector2(Keep(position.X, visible.X, corner.X, end.X), Keep(position.Y, visible.Y, corner.Y, end.Y));
        static float Keep(float x, float size, float from, float to) =>
            to - from <= size ? (from + to) / 2 : Math.Clamp(x, from + size / 2, to - size / 2);
    }

    void Place(IMap map)
    {
        var shift = map == null || TryResolve<IGameWindow>() is not { } window || _camera.Magnification <= 0
            ? 0
            : StatusBarHeight / 2 * window.GuiScale / _camera.Magnification;

        var visible = new Vector2(_position.X, _position.Y);
        if (map != null)
            visible = KeepInside(visible, GetVisibleSize(), GetCorner(map), new Vector2(map.MapData.Width * map.TileSize.X, map.MapData.Height * map.TileSize.Y));

        var position = new Vector3(visible.X, visible.Y + shift, _position.Z);
        if (_camera.Position != position)
            _camera.Position = position;
    }

    void Update(EngineUpdateEvent e)
    {
        var map = TryResolve<IMapManager>()?.Current;
        if (map == null)
            _locked = true;

        if (map == null && _velocity == Vector3.Zero) // Somebody else may have placed the camera
            return;

        if (map != null)
            UpdateMapSize();

        _position += _velocity * e.DeltaSeconds;
        if (_pause > 0) // The original draws as many pictures of the map as it can then. Here one per tick
        {
            if (TryResolve<IVideoManager>() is not { IsMapFrozen: true })
                for (float ticks = Math.Min(_pause, e.DeltaSeconds) * TicksPerSecond * TicksPerPicture; ticks > 0; ticks--)
                    Tick();

            _pause -= e.DeltaSeconds;
        }

        Place(map);
    }
}