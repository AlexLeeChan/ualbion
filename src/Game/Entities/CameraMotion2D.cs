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
/// The party is in the middle of what can be seen of the map above the status bar (Calculate_2D_camera_target_position).
/// Scripts move the camera by pixels, see <see cref="SceneCameraMoveEvent"/>, <see cref="SceneCameraJumpEvent"/> and <see cref="SceneViewEvent"/>.
/// </summary>
public class CameraMotion2D : Component
{
    const int StatusBarHeight = 48;
    static readonly Vector2 HalfView = new(180, 96); // Of the original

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
        On<SceneCameraJumpEvent>(e => MoveTo(new Vector2(e.X, e.Y) + HalfView));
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
        var result = new Vector2(position.X, position.Y);
        return _chosenMagnification == null ? result : Vector2.Max(result, HalfView); // The original never shows what is beyond the edge
    }

    void Place(IMap map)
    {
        var shift = map == null || TryResolve<IGameWindow>() is not { } window || _camera.Magnification <= 0
            ? 0
            : StatusBarHeight / 2 * window.GuiScale / _camera.Magnification;

        var position = _position with { Y = _position.Y + shift };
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

        if (_locked)
        {
            _position += _velocity * e.DeltaSeconds;
        }
        else
        {
            if (GetPartyPosition() is not { } posXy)
                return;

            var len2 = (new Vector2(_position.X, _position.Y) - posXy).LengthSquared();
            if (len2 < 0.25f)
            {
                _position = new Vector3(posXy, _position.Z);
            }
            else
            {
                var lerpRate = ReadVar(V.Game.Visual.Camera2D.LerpRate);
                _position = new Vector3(
                    ApiUtil.Lerp(_position.X, posXy.X, lerpRate * e.DeltaSeconds),
                    ApiUtil.Lerp(_position.Y, posXy.Y, lerpRate * e.DeltaSeconds),
                    map.BaseCameraHeight);
            }
        }

        Place(map);
    }
}