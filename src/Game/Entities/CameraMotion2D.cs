using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities;

/// <summary>
/// The party is in the middle of what can be seen of the map above the status bar (Calculate_2D_camera_target_position): 16 pixels to the right
/// of its square and 8 above the lowest row of it. Nothing beyond the edges of the map is seen, as long as it is large enough (Init_scroll).
/// The first row and the first column of our maps are made up, so the corner of the original is at (1,1) here.
/// Scripts move the camera by pixels, see <see cref="SceneCameraMoveEvent"/>, <see cref="SceneCameraJumpEvent"/> and <see cref="SceneViewEvent"/>.
/// </summary>
public class CameraMotion2D : Component
{
    const int StatusBarHeight = 48;
    static readonly Vector2 View = new(360, 192); // Of the original

    readonly ICamera _camera;
    Vector3 _position; // What is in the middle above the status bar
    Vector3 _velocity;
    bool _locked;
    float? _chosenMagnification; // Set while a scene has the view of the original

    public CameraMotion2D(ICamera camera)
    {
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));

        On<EngineUpdateEvent>(Update);
        On<BeginFrameEvent>(_ => _velocity = Vector3.Zero);
        On<CameraLockEvent>(_ => _locked = true);
        On<CameraUnlockEvent>(_ => _locked = false);
        // Map scripts (e.g. ShuttleCrashed_166) often camera_lock for a cutscene and then change
        // map without unlocking; the original engine resumes following the party on map load.
        On<MapInitEvent>(_ => { _locked = false; EndSceneView(); });
        On<ScriptEndedEvent>(_ => EndSceneView());
        On<SceneViewEvent>(_ => BeginSceneView());
        On<SceneCameraJumpEvent>(e => MoveTo(new Vector2(e.X, e.Y) + GetCorner() + View / 2));
        On<SceneCameraMoveEvent>(e => MoveTo(new Vector2(_position.X + e.X, _position.Y + e.Y)));

        On<CameraJumpEvent>(e =>
        {
            var map = TryResolve<IMapManager>()?.Current;
            _position = map == null
                ? new Vector3(e.X, e.Y, e.Z ?? _camera.Position.Z)
                : new Vector3(e.X, e.Y, 0) * map.TileSize + Offset * map.TileSize + new Vector3(0.1f, 0.1f, e.Z ?? map.BaseCameraHeight);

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

    void MoveTo(Vector2 position)
    {
        _position = new Vector3(position, _position.Z);
        Place(TryResolve<IMapManager>()?.Current);
    }

    void BeginSceneView()
    {
        _chosenMagnification ??= _camera.Magnification;
        Raise(new CameraMagnificationEvent(Math.Max(1, Resolve<IGameWindow>().GuiScale)));
        if (GetPartyPosition() is { } position && !_locked)
            MoveTo(position);
    }

    void EndSceneView()
    {
        if (_chosenMagnification is not { } magnification)
            return;

        _chosenMagnification = null;
        Raise(new CameraMagnificationEvent(magnification));
    }

    Vector2? GetPartyPosition()
    {
        var map = TryResolve<IMapManager>()?.Current;
        var party = TryResolve<IParty>();
        if (map == null || party == null || !party.StatusBarOrder.Any() || party.Leader == null)
            return null;

        var position = (party.Leader.GetPosition() + Offset) * map.TileSize;
        return Vector2.Max(new Vector2(position.X, position.Y), GetCorner() + GetVisibleSize() / 2); // The camera itself stops there too, and scripts go on from there
    }

    static Vector2 GetCorner(IMap map) => map == null ? Vector2.Zero : new Vector2(map.TileSize.X, map.TileSize.Y);
    Vector2 GetCorner() => GetCorner(TryResolve<IMapManager>()?.Current);

    /// <summary>In pixels of the map, without what is behind the status bar. Scenes ignore what a wider window shows more</summary>
    Vector2 GetVisibleSize()
    {
        if (_chosenMagnification != null || TryResolve<IGameWindow>() is not { } window || window.Size.X <= 0 || _camera.Magnification <= 0)
            return View;

        return (window.Size - new Vector2(0, StatusBarHeight * window.GuiScale)) / _camera.Magnification;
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

    /// <summary>
    /// The nearer the slower, but at least one pixel per picture of the original (Draw_2D_map), so that the camera arrives soon.
    /// Scenes that lock it on its way would otherwise begin a few pixels off.
    /// </summary>
    static float Approach(float from, float to, float rate, float seconds)
    {
        const float picturesPerSecond = 20;
        float step = (Math.Abs(to - from) * rate + picturesPerSecond) * seconds;
        return Math.Abs(to - from) <= step ? to : from + Math.Sign(to - from) * step;
    }

    void Update(EngineUpdateEvent e)
    {
        var map = TryResolve<IMapManager>()?.Current;
        if (map == null)
            _locked = true;

        if (map == null && _velocity == Vector3.Zero) // Somebody else may have placed the camera
            return;

        if (_locked)
        {
            _position += _velocity * e.DeltaSeconds;
        }
        else
        {
            if (GetPartyPosition() is not { } posXy)
                return;

            var rate = ReadVar(V.Game.Visual.Camera2D.LerpRate);
            _position = new Vector3(
                Approach(_position.X, posXy.X, rate, e.DeltaSeconds),
                Approach(_position.Y, posXy.Y, rate, e.DeltaSeconds),
                map.BaseCameraHeight);
        }

        Place(map);
    }
}