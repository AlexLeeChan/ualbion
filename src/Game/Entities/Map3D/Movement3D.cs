using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// The party walking, turning and looking around in 3D (3D_MOVE.C). It glides instead of going from field to field:
///   - Velocity.Y (arrow keys, middle of the screen) = forwards and backwards
///   - Velocity.X (Alt and arrow keys, left and right edge) = sideways
///   - Yaw = turning a bit at a time
///   - PartyTurn3DEvent (corners of the screen) = a quarter or half turn
///   - PartyLook3DEvent (Page up and down, middle of the upper and lower edge) = looking up and down
/// All amounts are multiples of what the arrow keys do.
/// </summary>
public class Movement3D : Component
{
    // In the original a clock tick of 1/60 s moves the party by so many 4096ths of a field, whatever the size of the field
    const float TicksPerSecond = GameTime.TicksPerSecondIn3D;
    const float ForwardSpeed = 166 * TicksPerSecond / 4096; // 3.2 fields per second
    const float BackwardSpeed = 100 * TicksPerSecond / 4096;
    const float SidewaysSpeed = 67 * TicksPerSecond / 4096;
    const float TurnRate = 40 * TicksPerSecond / 16384 * MathF.Tau; // 70 degrees per second
    const float QuickTurnSpeed = 225 * MathF.PI / 180; // 11.25 degrees per picture, about 20 pictures per second

    const float SpinSpeed = MathF.Tau / 16 * GameTime.PicturesPerSecond;

    const float LongestFrame = 0.25f;
    const float LongestStep = 0.02f; // In fields. Shorter than the margin at the walls, so nothing can be jumped over

    readonly ICamera _camera;
    bool _noClip;
    float _remainingTurn;
    float _quickTurnScale = 1; // When the player has asked for it
    AlbionTaskCore _spin; // While the floor spins
    float _frameSeconds = 1 / 60.0f;
    int _tileX = -1;
    int _tileY = -1;

    // The camera is injected (the rendered DungeonScene camera the leader's position is bound to)
    // so rotation and collision read/write the SAME camera, not whatever TryResolve finds.
    public Movement3D(ICamera camera)
    {
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        On<PartyMove3DEvent>(OnMove);
        On<PartyJumpEvent>(e => (_tileX, _tileY) = (e.X, e.Y)); // That is no step. Whoever teleports takes care of the goal
        On<PartyTurn3DEvent>(e =>
        {
            if (!IsFree)
                return;

            _remainingTurn -= e.YawDegrees * MathF.PI / 180; // The yaw grows to the left
            _quickTurnScale = TurnScale;
        });
        On<PartyLook3DEvent>(OnLook);
        On<PartyFace3DEvent>(e =>
        {
            float difference = MathF.Atan2(_camera.Position.X / TileSize.X - e.X, _camera.Position.Z / TileSize.Z - e.Y) - _camera.Yaw;
            _remainingTurn = MathF.IEEERemainder(difference, MathF.Tau);
            _quickTurnScale = 1;
        });
        On<PartyTurnEvent>(OnTurn);
        OnAsync<SpinnerEvent>(Spin);
        On<CameraJumpEvent>(e => (_tileX, _tileY) = (e.X, e.Y)); // Whoever sends the party somewhere says so himself
        On<EngineUpdateEvent>(e =>
        {
            _frameSeconds = Math.Clamp(e.DeltaSeconds, 0.001f, LongestFrame);
            ContinueQuickTurn();
            CheckTile();
        });
        On<NoClipEvent>(_ =>
        {
            _noClip = !_noClip;
            Info($"Clipping {(_noClip ? "off" : "on")}");
        });
    }

    (int, int) Tile
    {
        get
        {
            var size = TileSize;
            return ((int)MathF.Floor(_camera.Position.X / size.X), (int)MathF.Floor(_camera.Position.Z / size.Z));
        }
    }

    Vector3 TileSize => TryResolve<IMapManager>()?.Current?.TileSize ?? new Vector3(512);

    // Behind texts and questions the player can't steer, as nothing moves on the map while its time stands still
    bool IsFree => TryResolve<IClock>() is not { IsRunning: false };

    static float LimitFrame(float seconds, float scale) => MathF.Min(seconds, LongestFrame / scale); // Whoever turns faster doesn't jump farther when a picture takes long
    float TurnScale => TurnSpeeds.GetScale(ReadVar(V.User.Gameplay.TurnSpeed));

    void OnMove(PartyMove3DEvent e)
    {
        if (!IsFree)
            return;

        if (e.Pitch != 0)
            _camera.Pitch += e.Pitch * _frameSeconds;

        if (e.Yaw != 0)
        {
            float scale = TurnScale;
            _camera.Yaw -= e.Yaw * TurnRate * scale * LimitFrame(_frameSeconds, scale);
        }

        if (e.Velocity == Vector2.Zero)
            return;

        // #47: an over-encumbered party can't move (turning/looking above is still allowed). Drop
        // items via the inventory to recover.
        var overloaded = State.Player.PartyEncumbrance.FirstOverloaded(TryResolve<IParty>());
        if (overloaded != null)
        {
            ShowOverloadWarning(overloaded); // At every attempt, as the message vanishes after a while (Before_move)
            return;
        }

        var distance = Vector3.Transform(
            new Vector3(e.Velocity.X * SidewaysSpeed, 0, -e.Velocity.Y * (e.Velocity.Y > 0 ? ForwardSpeed : BackwardSpeed)) * _frameSeconds,
            Quaternion.CreateFromYawPitchRoll(_camera.Yaw, 0, 0));

        int steps = (int)MathF.Ceiling(MathF.Max(MathF.Abs(distance.X), MathF.Abs(distance.Z)) / LongestStep);
        var step = new Vector2(distance.X, distance.Z) / steps;
        for (int i = 0; i < steps && TryStep(step); i++)
        {
            var position = _camera.Position;
            if (CheckTile() && (!IsSubscribed || _camera.Position != position || TryResolve<IEventManager>()?.Contexts.Count > 0))
                break; // Whatever happens on the new field comes first
        }
    }

    bool TryStep(Vector2 step)
    {
        var size = TileSize;
        var position = new Vector2(_camera.Position.X / size.X, _camera.Position.Z / size.Z);
        if (!_noClip && TryResolve<ICollisionManager>() is { } detector)
            step = Collision3DStep.Slide(detector, position, step, Collision3DStep.MarginFor(size.X), Collision3DStep.PartyClass);

        if (step == Vector2.Zero)
            return false;

        _camera.Position += new Vector3(step.X * size.X, 0, step.Y * size.Z);
        return true;
    }

    // Returns true when the party has come to another field
    bool CheckTile()
    {
        var tile = Tile;
        if (tile == (_tileX, _tileY))
            return false;

        bool isFirst = _tileX == -1;
        (_tileX, _tileY) = tile;
        if (isFirst)
            return false;

        Raise(new PlayerEnteredTileEvent(_tileX, _tileY));
        return true;
    }

    /// <summary>Two times round and then on to a direction, always the longer way (Spinner_event). Direction 4 is any other than the one before</summary>
    AlbionTask Spin(SpinnerEvent e)
    {
        const int any = 4;
        int now = (int)Facing.FromLookDirection(_camera.LookDirection);
        int goal = e.Unk1 == any ? (now + 1 + Resolve<IRandom>().Generate(3)) % 4 : e.Unk1 & 3;

        float toTheLeft = (Facing.ToYaw((Direction)goal) - _camera.Yaw) % MathF.Tau;
        if (toTheLeft < 0)
            toTheLeft += MathF.Tau;
        if (toTheLeft is < 1e-4f or > MathF.Tau - 1e-4f)
            return AlbionTask.CompletedTask;

        _remainingTurn = toTheLeft > MathF.PI ? 2 * MathF.Tau + toTheLeft : toTheLeft - 3 * MathF.Tau;
        _spin = new AlbionTaskCore("Movement3D.Spin");
        return _spin.UntypedTask;
    }

    void ContinueQuickTurn()
    {
        if (_remainingTurn == 0)
            return;

        float speed = _spin == null ? QuickTurnSpeed * _quickTurnScale * LimitFrame(_frameSeconds, _quickTurnScale) : SpinSpeed * _frameSeconds;
        float step = MathF.Min(speed, MathF.Abs(_remainingTurn)) * MathF.Sign(_remainingTurn);
        _camera.Yaw += step;
        _remainingTurn -= step;
        if (MathF.Abs(_remainingTurn) < 1e-4f)
            EndTurn();
    }

    void EndTurn()
    {
        _remainingTurn = 0;
        var spin = _spin;
        _spin = null;
        spin?.Complete();
    }

    void OnLook(PartyLook3DEvent e)
    {
        const float limit = DungeonCamera.ViewHeight / 2f;
        if (_camera is not DungeonCamera eyes)
            return;

        if (e.Steps > 0 && eyes.Horizon < limit || e.Steps < 0 && eyes.Horizon > -limit)
            eyes.Horizon += e.Steps * DungeonCamera.LookStep;
    }

    void OnTurn(PartyTurnEvent e)
    {
        // Absolute facing request (save-restore / map-entry establishes PartyDirection). Snap the
        // camera instantly so loading a dungeon doesn't spin the view.
        if (e.Direction == Direction.Unchanged)
            return;

        _camera.Yaw = Facing.ToYaw(e.Direction);
        EndTurn();
    }

    void ShowOverloadWarning(IPlayer member)
    {
        Raise(new SetContextEvent(UAlbion.Game.Text.ContextType.Subject, member.Id));
        var tf = TryResolve<UAlbion.Game.Text.ITextFormatter>();
        if (tf != null)
            Raise(new DescriptionTextEvent(tf.Format(UAlbion.Base.SystemText.Misc_XIsCarryingTooMuch)));
    }
}
