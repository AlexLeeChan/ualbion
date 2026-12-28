using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Settings;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map2D;

public class PartyCaterpillar : ServiceComponent<IMovement>, IMovement
{
    readonly MovementSettings _settings;
    readonly PlayerMovementState _state;

    readonly (Vector3, int)[] _trail; // Positions (tile coordinates) and frame numbers.
    readonly (int, bool)[] _playerOffsets = new (int, bool)[SavedGame.MaxPartySize]; // int = trail offset, bool = isMoving
    readonly Queue<(int X, int Y)> _scriptedSteps = [];
    Vector2 _direction;
    int _trailOffset;
    public Direction FacingDirection => _state.FacingDirection;
    public (int X, int Y) Position => _state.HasTarget ? (_state.MoveToX, _state.MoveToY) : (_state.X, _state.Y);
    int TrailLength => SavedGame.MaxPartySize * _settings.MaxTrailDistance; // Number of past positions to store

    public PartyCaterpillar(Vector2 initialPosition, Direction initialDirection, MovementSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        _state = new PlayerMovementState
        {
            X = (ushort)initialPosition.X,
            Y = (ushort)initialPosition.Y,
            FacingDirection = initialDirection
        };

        _trail = new (Vector3, int)[TrailLength];
        _trailOffset = _trail.Length - 1;
        for (int i = 0; i < _playerOffsets.Length; i++)
            _playerOffsets[i] = (_trailOffset - i * _settings.MinTrailDistance, false);

        var offset = initialDirection switch
        {
            Direction.West => new Vector2(1.0f, 0.0f),
            Direction.East => new Vector2(-1.0f, 0.0f),
            Direction.North => new Vector2(0.0f, -1.0f),
            Direction.South => new Vector2(0.0f, 1.0f),
            _ => Vector2.Zero
        } / _settings.TicksPerTile;

        for (int i = 0; i < _trail.Length; i++)
        {
            var position = initialPosition + offset * i;
            _trail[_trailOffset - i] = (To3D(position), settings.GetSpriteFrame(_state));
        }

        var oldTicksPerTile = _settings.TicksPerTile;
        var oldTicksPerFrame = _settings.TicksPerFrame;

        After<DebugFlagEvent>(_ =>
        {
            var debugFlags = ReadVar(V.User.Debug.DebugFlags);
            if ((debugFlags & DebugFlags.FastMovement) != 0)
            {
                _settings.TicksPerTile = (oldTicksPerTile + 3) / 4;
                _settings.TicksPerFrame = (oldTicksPerFrame + 3) / 4;
            }
            else
            {
                _settings.TicksPerTile = oldTicksPerTile;
                _settings.TicksPerFrame = oldTicksPerFrame;
            }

        });

        On<FastClockEvent>(_ =>
        {
            if (TryResolve<IClock>() is not { IsRunning: false }) // A monster has attacked in this moment. The next square has to wait
                Update();
        });
        On<PartyMoveEvent>(e =>
        {
            // The context alone doesn't say who gives the order: it stays that of the scene while the scene waits, and a key that is
            // held down raises the same event in every picture
            if (Context is EventContext { EventSet: ScriptEventSet, Node: { } step } && ReferenceEquals(step.Event, e))
                _scriptedSteps.Enqueue((e.X, e.Y));
            else if (IsFree)
                _direction += new Vector2(e.X, e.Y);
        });
        On<PartyJumpEvent>(e =>
        {
            var position = new Vector2(e.X, e.Y);
            for (int i = 0; i < _trail.Length; i++)
                _trail[i] = (To3D(position), _settings.GetSpriteFrame(_state));

            _state.X = (ushort)e.X;
            _state.Y = (ushort)e.Y;

            // MAP-03: clear any in-flight step, else a same-map teleport landing mid-walk lerps
            // from the new tile toward the STALE target and slides onto the wrong tile (firing
            // PlayerEnteredTile there). Snap solidly to the destination.
            _state.HasTarget = false;
            _state.Pause = 0;
            _state.SlideDirection = _state.WayBack = Direction.Unchanged;
            _scriptedSteps.Clear();
            _state.MoveToX = (ushort)e.X;
            _state.MoveToY = (ushort)e.Y;
            _state.PixelX = _settings.TileWidth * e.X;
            _state.PixelY = _settings.TileHeight * e.Y;
            Raise(new PartyPlacedEvent());
        });

        On<PartyTurnEvent>(e =>
        {
            var (position3d, _) = _trail[_trailOffset];
            var position = new Vector2(position3d.X, position3d.Y);
            _state.FacingDirection = e.Direction;
            MoveLeader(position);
            Raise(new PartyPlacedEvent());
        });

        On<NoClipEvent>(_ =>
        {
            _state.NoClip = !_state.NoClip;
            Info($"Clipping {(_state.NoClip ? "off" : "on")}");
        });
    }

    /// <summary>The player can't steer while the time stands still, e.g. behind a text, or while a scene leads the party</summary>
    bool IsFree =>
        TryResolve<IClock>() is not { IsRunning: false }
        && TryResolve<IEventManager>()?.Contexts.Any(x => x.EventSet is ScriptEventSet) != true;

    int OffsetAge(int offset) => offset > _trailOffset ? _trailOffset - (offset - _trail.Length) : _trailOffset - offset;

    void Update()
    {
        if (!_state.HasTarget && _scriptedSteps.TryDequeue(out var step))
        {
            _direction = Vector2.Zero;
            Movement2D.StartScriptedStep(_state, step.X, step.Y);
        }

        // #47: an over-encumbered party can't move (the original halts movement + warns). Allow
        // turning/standing; only block an actual step. Drop items via the inventory to recover.
        if (_direction != Vector2.Zero)
        {
            var overloaded = State.Player.PartyEncumbrance.FirstOverloaded(TryResolve<IParty>());
            if (overloaded != null)
            {
                ShowOverloadWarning(overloaded); // At every attempt, as the message vanishes after a while (Before_move)
                _direction = Vector2.Zero;
                MoveFollowers();
                return;
            }
        }

        if (Movement2D.Update(_state,
                _settings,
                Resolve<IGround2D>(),
                (int)_direction.X,
                (int)_direction.Y,
                OnEnteredTile))
        {
            MoveLeader(new Vector2(
                _state.PixelX / _settings.TileWidth,
                _state.PixelY / _settings.TileHeight));
        }

        _direction = Vector2.Zero;
        MoveFollowers();
    }

    void OnEnteredTile(int x, int y) => Raise(new PlayerEnteredTileEvent(x, y));

    void ShowOverloadWarning(IPlayer member)
    {
        Raise(new SetContextEvent(UAlbion.Game.Text.ContextType.Subject, member.Id));
        var tf = TryResolve<UAlbion.Game.Text.ITextFormatter>();
        if (tf != null)
            Raise(new DescriptionTextEvent(tf.Format(UAlbion.Base.SystemText.Misc_XIsCarryingTooMuch)));
    }

    void MoveLeader(Vector2 position)
    {
        _trailOffset++;
        if (_trailOffset >= _trail.Length)
            _trailOffset = 0;

        _trail[_trailOffset] = (To3D(position), _settings.GetSpriteFrame(_state));
        _playerOffsets[0] = (_trailOffset, true);
    }

    void MoveFollowers()
    {
        for (int i = 1; i < _playerOffsets.Length; i++)
        {
            int predecessorAge = OffsetAge(_playerOffsets[i - 1].Item1);
            int myAge = OffsetAge(_playerOffsets[i].Item1);

            if (_playerOffsets[i].Item2 || myAge - predecessorAge > _settings.MaxTrailDistance)
            {
                int newOffset = _playerOffsets[i].Item1 + 1;
                if (newOffset >= _trail.Length)
                    newOffset = 0;

                bool keepMoving = (OffsetAge(newOffset) - predecessorAge) > _settings.MinTrailDistance;
                _playerOffsets[i] = (newOffset, keepMoving);
            }
        }
    }

    public (Vector3, int) GetPositionHistory(int followerIndex)
        => followerIndex >= _playerOffsets.Length
            ? (Vector3.Zero, 0)
            : _trail[_playerOffsets[followerIndex].Item1];

    Vector3 To3D(Vector2 position) => new(position, _settings.GetDepth(position.Y));
}