using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// Somebody or something on a 3D map that isn't part of the building: people, monsters, moving objects (the 3D half of NPCS.C).
/// <list type="bullet">
/// <item>Those with a path are where their daily plan says, in between of two entries of it on a straight line. Nothing stops them.
/// Those on a round trip count for themselves, see <see cref="RoundTrip"/>.</item>
/// <item>Those who stroll go straight on for a while, or until something is in the way, and then turn by 70 to 110 degrees.</item>
/// <item>Those who hunt come straight at the party as long as they can see it. When they get stuck, they try to walk
/// around on one side, then on the other one, then backwards. Without seeing the party, they stroll once they have been woken up.</item>
/// </list>
/// All of them walk around the same obstacles as the party. <see cref="NpcManager3D"/> calls them one after the other.
/// </summary>
public class Npc3D : GameComponent
{
    const float SpeedInCm = 6 * GameTime.TicksPerSecondIn3D; // Per second, on every map
    const float SecondsPerPicture = 1.0f / GameTime.PicturesPerSecond; // Some durations of the original are counted in pictures
    const int StrollLength = 200;
    const int DetourLength = 75;
    const float ReactionRadius = 1.5f; // From here a monster attacks

    enum ChaseState : byte { Waiting, Hunting, Strolling, AroundLeft, AroundRight, Backwards }

    readonly NpcState _state;
    readonly MapNpc _mapData;
    readonly TilemapRequest _properties;
    readonly LogicalMap3DView _map;
    readonly byte _number;
    readonly List<(MapObject Object, Vector3 Offset)> _parts = [];
    Vector2 _position; // Of the middle, in fields
    Vector2 _direction; // Where a stroller is going, length 1 or 0
    float _pathLeft; // In pictures
    bool _isFighting;
    bool _isShown = true;

    /// <summary>What Npc3D has to know about its map</summary>
    public record LogicalMap3DView(int Width, int Height, float TileSize, Func<int, int, bool> BlocksSight, Func<ObjectGroup> Group);

    public Npc3D(NpcState state, MapNpc mapData, TilemapRequest properties, LogicalMap3DView map, byte number)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _mapData = mapData ?? throw new ArgumentNullException(nameof(mapData));
        _properties = properties ?? throw new ArgumentNullException(nameof(properties));
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _number = number;
        _position = LoadPosition();

        OnAsync<TriggerPersonEvent>(e => e.NpcNum == _number ? e.Run(Exchange, HasEvent ? BuildEvent(e.Type) : null) : AlbionTask.CompletedTask);
        OnAsync<TalkTo3DEvent>(e =>
        {
            if (e.NpcNum != _number || SelectionHandler3D.BuildNpcInteraction(_state, Assets) is not { } talk)
                return AlbionTask.CompletedTask;

            Raise(new PartyFace3DEvent(_position.X, _position.Y));
            return RaiseA(talk);
        });
    }

    // The daily plans have an entry for every 75 seconds
    bool AreMonstersWaiting => TryResolve<IGameState>()?.MonsterPause > 0; // The party has fled
    internal NpcState State => _state;
    public byte Number => _number;
    /// <summary>He has only just come to this field, so he has already done what he does there. See <see cref="NpcManager3D"/></summary>
    internal bool IsOnNewSquare { get; set; }
    internal bool HasEvent => _state.EventIndex != EventNode.UnusedEventId;
    /// <summary>A monster or the like that sees the party. It is no use to lie down then</summary>
    internal bool IsWatching { get; private set; }
    public Vector2 Position => _position;
    internal ObjectGroup Group => _map.Group();
    internal bool IsMonster => _state.Type == NpcType.Monster;

    /// <summary>Does somebody who clicks here get more than the menu of the place? The same as in <see cref="SelectionHandler3D"/></summary>
    internal bool CanBeAddressed => !IsMonster && (HasEvent ? (_state.Triggers & UsableFields.Any) != 0 : SelectionHandler3D.BuildNpcInteraction(_state, Assets) != null);
    internal bool IsHighlighted { set { foreach (var (part, _) in _parts) part.IsHighlighted = value; } }
    internal (int X, int Y) Tile => ((int)MathF.Floor(_position.X), (int)MathF.Floor(_position.Y));

    /// <summary>Not switched off, and on its plan it isn't somewhere else</summary>
    public bool IsPresent =>
        !_state.Id.IsNone
        && _position is { X: >= 1, Y: >= 1 }
        && TryResolve<IGameState>()?.IsNpcDisabled(MapId.None, _number) != true;

    bool HasPath => _state.MovementType is NpcMovement.Waypoints or NpcMovement.Waypoints2;

    protected override void Subscribed()
    {
        MoveParts();
        ShowOrHide();
    }

    public void AddPart(MapObject obj, int tileX, int tileY)
    {
        if (obj == null)
            return;

        AttachChild(obj);
        // The per-part offset is whatever Build added beyond the tile contribution, so the
        // group can be repositioned to any tile by re-adding the tile contribution.
        var tileContribution = (tileX + 0.5f) * _properties.HorizontalSpacing + (tileY + 0.5f) * _properties.VerticalSpacing;
        _parts.Add((obj, obj.InitialPosition - tileContribution));
    }

    /// <summary>Somebody was switched on or off. When nothing has changed, nothing happens (Update_NPC_present_status)</summary>
    internal void UpdatePresence(bool isOn)
    {
        if (isOn == (_state.WasActive != 0))
            return;

        _state.WasActive = (ushort)(isOn ? 1 : 0);
        if (isOn)
            BeginTrip();
    }

    void BeginTrip()
    {
        if (_state.MovementType == NpcMovement.Waypoints2 && _mapData.Waypoints is { Length: > 1 } path)
            RoundTrip.Begin(_state, EntryAt(path, 0));
    }

    NpcWaypoint EntryAt(NpcWaypoint[] path, int index) => RoundTrip.At(path, index, _map.Width, _map.Height);

    /// <param name="seconds">For those who walk by themselves</param>
    /// <param name="isNextStep">Do the next 75 seconds of the game begin?</param>
    internal void Move(float seconds, bool isNextStep)
    {
        ShowOrHide();
        if (_state.Id.IsNone || TryResolve<IGameState>()?.IsNpcDisabled(MapId.None, _number) == true)
            return;

        var old = _position;
        switch (_state.MovementType)
        {
            case NpcMovement.Waypoints or NpcMovement.Waypoints2: FollowPath(isNextStep); break;
            case NpcMovement.RandomWander: Stroll(seconds); break;
            case NpcMovement.ChaseParty: Hunt(seconds); break;
        }

        bool hasMoved = _position != old;
        foreach (var (obj, _) in _parts)
            obj.IsStandingStill = !hasMoved && (_mapData.Flags & MapNpcFlags.Unk5) == 0;

        if (hasMoved)
        {
            MoveParts();
            SavePosition();
        }
    }

    void ShowOrHide()
    {
        bool isShown = IsPresent;
        if (isShown == _isShown)
            return;

        _isShown = isShown;
        foreach (var (obj, _) in _parts)
            obj.IsActive = isShown;
    }

    void FollowPath(bool isNextStep)
    {
        if (_mapData.Waypoints is not { Length: > 1 } path || TryResolve<IGameState>() is not { } game)
            return;

        double steps = game.Time.TimeOfDay.TotalSeconds / GameTime.SecondsPerStep;
        if (_state.MovementType == NpcMovement.Waypoints)
            RoundTrip.SetWay(_state, EntryAt(path, (int)steps), EntryAt(path, (int)steps + 1));
        else if (isNextStep)
            RoundTrip.GoOnIn3D(_state, path, _map.Width, _map.Height);

        _position = PathPosition(new((byte)_state.OldX, (byte)_state.OldY), new((byte)_state.MoveToX, (byte)_state.MoveToY), (float)(steps - Math.Floor(steps)));
    }

    /// <summary>Between two entries of a plan. An entry without coordinates means that the person is somewhere else</summary>
    public static Vector2 PathPosition(NpcWaypoint from, NpcWaypoint to, float progress)
    {
        if (from is { X: 0, Y: 0 } || to is { X: 0, Y: 0 })
            return Vector2.Zero;

        return Vector2.Lerp(new Vector2(from.X, from.Y), new Vector2(to.X, to.Y), progress) + new Vector2(0.5f);
    }

    void Stroll(float seconds)
    {
        _pathLeft -= seconds / SecondsPerPicture;
        if (_direction != Vector2.Zero && Walk(_direction, seconds) && _pathLeft > 0)
            return;

        var random = Resolve<IRandom>();
        int turn = 70 + random.Generate(40);
        int angle = (_state.Angle + (random.Generate(2) == 0 ? turn : 360 - turn)) % 360;
        _state.Angle = (ushort)angle;
        _direction = new Vector2(MathF.Cos(angle * MathF.PI / 180), -MathF.Sin(angle * MathF.PI / 180));
        _pathLeft = StrollLength;
    }

    void Hunt(float seconds)
    {
        var state = (ChaseState)_state.Unk29;
        IsWatching = false;
        if (PartyPosition is not { } party || !CanSee(party))
        {
            if (state == ChaseState.Waiting)
                return;

            if (state != ChaseState.Strolling)
            {
                _state.Unk29 = (byte)ChaseState.Strolling;
                _direction = Vector2.Zero;
            }

            if (!AreMonstersWaiting)
                Stroll(seconds);
            return;
        }

        IsWatching = _state.Type is NpcType.Monster or NpcType.Prop;
        if (state is ChaseState.Waiting or ChaseState.Strolling)
            state = ChaseState.Hunting;

        if (!AreMonstersWaiting)
        {
            _pathLeft -= seconds / SecondsPerPicture;
            if (_pathLeft <= 0)
                state = ChaseState.Hunting;

            var way = party - _position;
            way = state switch
            {
                ChaseState.AroundLeft => new Vector2(way.Y, -way.X),
                ChaseState.AroundRight => new Vector2(-way.Y, way.X),
                ChaseState.Backwards => -way,
                _ => way
            };

            // The original starts all over as soon as somebody has moved at all, so it hardly gets anywhere
            if (Walk(way, seconds))
            {
                if (ReadVar(V.User.Debug.OriginalFaults))
                    state = ChaseState.Hunting;
            }
            else if (state != ChaseState.Backwards)
            {
                state++;
                if (state == ChaseState.Strolling) // Comes behind Hunting
                    state = ChaseState.AroundLeft;
                _pathLeft = DetourLength;
            }
        }

        _state.Unk29 = (byte)state;
    }

    // Returns false when there was no way at all
    bool Walk(Vector2 way, float seconds)
    {
        float length = way.Length();
        if (length == 0)
            return false;

        float distance = MathF.Min(SpeedInCm * seconds / _map.TileSize, length);
        var step = way * distance / length;
        if (TryResolve<ICollisionManager>() is { } detector)
            step = Collision3DStep.Slide(new Obstacles(detector, TryResolve<INpcBodies>(), PartyPosition, this), _position, step, Collision3DStep.MarginFor(_map.TileSize), _state.NoClip ? 1 : 0);

        if (step == Vector2.Zero)
            return false;

        _position += step;
        return true;
    }

    // For everybody else the party is in the way, but nobody is in his own way
    sealed class Obstacles(ICollisionManager others, INpcBodies bodies, Vector2? party, Npc3D self) : ICollisionManager
    {
        public bool IsOccupied(int fromX, int fromY, int toX, int toY) => others.IsOccupied(fromX, fromY, toX, toY);
        public bool IsTileBlocked(int tileX, int tileY, int collisionClass) => others.IsTileBlocked(tileX, tileY, collisionClass);
        public bool IsBlockedAt(float posX, float posZ, int collisionClass) => IsTileBlocked((int)posX, (int)posZ, collisionClass) || HitsObjectAt(posX, posZ, collisionClass);
        public void Register(IMovementCollider collider) => throw new NotSupportedException();
        public void Unregister(IMovementCollider collider) => throw new NotSupportedException();
        public bool HitsObjectAt(float posX, float posZ, int collisionClass) => IsInTheWay(float.NaN, float.NaN, posX, posZ, collisionClass);
        public bool IsInTheWay(float fromX, float fromZ, float toX, float toZ, int collisionClass)
        {
            if (bodies == null)
                return others.IsInTheWay(fromX, fromZ, toX, toZ, collisionClass);

            // The party has no body of its own. It keeps the same distance from others as they do from the party
            if (party is { } p && bodies.Hits(self.Group, p, new Vector2(fromX, fromZ), new Vector2(toX, toZ), collisionClass))
                return true;

            bodies.Mover = self;
            try { return others.IsInTheWay(fromX, fromZ, toX, toZ, collisionClass); }
            finally { bodies.Mover = null; }
        }
    }

    Vector2? PartyPosition => TryResolve<IParty>()?.Leader?.GetPosition() is { } p ? new Vector2(p.X, p.Z) : null;

    bool CanSee(Vector2 party) =>
        IsInLineOfSight(_map.BlocksSight, Tile, ((int)MathF.Floor(party.X), (int)MathF.Floor(party.Y)));

    /// <summary>
    /// Is a straight line between two fields free, from the first field on (Check_line_of_sight)? The last one before
    /// the party isn't looked at.
    /// </summary>
    public static bool IsInLineOfSight(Func<int, int, bool> blocksSight, (int X, int Y) from, (int X, int Y) to)
    {
        ArgumentNullException.ThrowIfNull(blocksSight);
        foreach (var (x, y) in FieldLine.Between(from, to, includeStart: true))
            if (blocksSight(x, y))
                return false;

        return true;
    }

    /// <summary>What happens when he gets near the party or comes to another field</summary>
    internal void React()
    {
        if (PartyPosition is not { } party || !IsPresent)
            return;

        var partyTile = ((int)MathF.Floor(party.X), (int)MathF.Floor(party.Y));
        if (IsMonster && !_isFighting && !AreMonstersWaiting && (party - _position).Length() <= ReactionRadius && HasFreeWayTo(partyTile))
        {
            _isFighting = true;
            Raise(new PartyFace3DEvent(_position.X, _position.Y));
            _ = Fight();
            return;
        }

        // The square is kept in the saved game. Whoever has just arrived comes to his first one (Set_NPC_position). Monsters set off things as well
        var tile = Tile;
        if (tile == (_state.X2, _state.Y2))
            return;

        IsOnNewSquare = true;
        (_state.X2, _state.Y2) = ((ushort)tile.X, (ushort)tile.Y);
        if ((_mapData.Flags & MapNpcFlags.MoveA2) != 0)
            Raise(new NpcEnteredTileEvent(_number, tile.X, tile.Y));

        if (tile == partyTile && FindEvent(TriggerType.Normal) is { } e)
            Raise(e);
    }

    async AlbionTask Fight()
    {
        // Some of them have the mark of people with a single sentence as well, so their number was taken for that of a text
        var group = new MonsterGroupId(AssetType.MonsterGroup, _state.Id.Id);
        bool isBeaten = await MonsterEncounter.Begin(Exchange, this, group, _state.Id);
        _isFighting = false;
        if (isBeaten)
            Raise(new NpcOffEvent(_number));
        else // Whoever has fled has a head start before all of them
            Raise(new MonstersPauseEvent());
    }

    /// <summary>His own event, if he has one for this deed</summary>
    internal TriggerChainEvent FindEvent(TriggerType type) =>
        !IsMonster && IsPresent && HasEvent && (_state.Triggers & type.ToBitField()) != 0 ? BuildEvent(type) : null;

    internal TriggerChainEvent BuildEvent(TriggerType type) => new(_state.EventSet, _state.EventIndex, new EventSource(_state.Id, type));

    bool HasFreeWayTo((int X, int Y) target)
    {
        if (TryResolve<ICollisionManager>() is not { } detector)
            return true;

        return !FieldLine.IsBlocked(detector, Tile, target, _state.NoClip ? 1 : 0);
    }

    // The original goes by the exact position when it loads a game, in cm from the south-west corner of the map
    Vector2 LoadPosition()
    {
        if (!HasPath && (_state.PixelX != 0 || _state.PixelY != 0))
        {
            var exact = new Vector2(1 + _state.PixelX / _map.TileSize, _map.Height - _state.PixelY / _map.TileSize);
            if ((int)exact.X == _state.X && (int)exact.Y == _state.Y)
                return exact;
        }

        return _state is { X: 0, Y: 0 } ? Vector2.Zero : new Vector2(_state.X + 0.5f, _state.Y + 0.5f);
    }

    void SavePosition()
    {
        var (x, y) = _position == Vector2.Zero ? (0, 0) : Tile;
        (_state.X, _state.Y) = ((ushort)x, (ushort)y);
        _state.PixelX = x == 0 ? 0 : (int)((_position.X - 1) * _map.TileSize);
        _state.PixelY = x == 0 ? 0 : (int)((_map.Height - _position.Y) * _map.TileSize);
    }

    internal void InitialisePosition(bool isOn)
    {
        SavePosition();
        _state.Unk42 = 30; // Speed
        UpdatePresence(isOn);

        // The original goes on flying to a square outside of the map after loading a game (Init_NPC_data only cleans the plans of those who arrive)
        if (_state.OldX >= _map.Width || _state.OldY >= _map.Height || _state.MoveToX >= _map.Width || _state.MoveToY >= _map.Height)
            BeginTrip();
    }

    void MoveParts()
    {
        var tileContribution = _position.X * _properties.HorizontalSpacing + _position.Y * _properties.VerticalSpacing;
        foreach (var (obj, offset) in _parts)
            obj.Position = tileContribution + offset;
    }

    public override string ToString() => $"Npc3D {_state.Id} @ ({_position.X:F1},{_position.Y:F1}) {_state.MovementType}";
}
