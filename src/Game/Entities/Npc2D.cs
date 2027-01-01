using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities;

/// <summary>
/// Somebody or something that moves on a 2D map: people, monsters, animals, things (the 2D half of NPCS.C).
/// <list type="bullet">
/// <item>Everybody takes one step for every 75 seconds of the game and needs all of them for it. A quarter turn takes as long.</item>
/// <item>Those with a daily plan are where it says, and nothing stops them.</item>
/// <item>Those who stroll go in one of eight directions for 1 to 7 steps, or until they are stuck, then in another one.</item>
/// <item>Those who hunt come straight at the party as soon as it is near enough. Outdoors that means 10 squares, in houses and
/// towns they always know where it is. When they are stuck they try the one side, then the other one, then they go back. Without
/// seeing the party they stroll once they have been woken up.</item>
/// </list>
/// All of them but those with a plan walk around things like the party does, see <see cref="Walk2D"/>. <see cref="NpcManager2D"/>
/// calls them one after the other. What scripts let people do comes on top of it.
/// </summary>
public class Npc2D : GameComponent
{
    static readonly Vector2 LargeTileOffset = new(1, 1);
    static readonly Vector2 LargeSize = new(2, 3);
    static readonly Vector2 SmallSize = new(1, 2);
    const float SecondsPerPicture = 1.0f / GameTime.PicturesPerSecond;
    const int DetourLength = 16; // In steps
    const int RetreatLength = 32;
    const int SightOutdoors = 10; // In squares

    enum ChaseState : byte { Waiting, Hunting, Strolling, AroundRight, AroundLeft, Backwards } // The numbers are in saved games

    readonly Func<(int, int), (int, int)> _getDesiredDirectionDelegate = x => x;
    readonly NpcState _state;
    readonly MapNpc _mapData;
    readonly MapSprite _sprite;
    readonly byte _npcNumber;
    readonly bool _isLarge;
    readonly Func<int, int, SitMode> _getPosture;
    readonly Vector3 _tileSize;
    bool _isLocked;
    bool _scriptedMovePending; // #90: a scripted NpcMove is in flight; suppress movement-type AI until done
    bool _isFighting;

    MovementSettings _moveSettings;
    MovementSettings _scriptSettings;
    IGround2D _ground;
    int _targetX;
    int _targetY;
    readonly Offstage _offstage = new(); // Behind the edge of a scene
    bool _isStaged; // A scene has placed him or led him, and neither has let go of him nor is over

    internal byte Number => _npcNumber;
    internal NpcState State => _state;
    public override string ToString() => $"Npc {_npcNumber} @ ({_state.X},{_state.Y}) {_state.Id} {_sprite.Id}";

    public Npc2D(Container sceneObjects, NpcState state, MapNpc definition, byte npcNumber, bool isLarge, Vector3 tileSize, Func<int, int, SitMode> getPosture = null)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _mapData = definition ?? throw new ArgumentNullException(nameof(definition));
        _npcNumber = npcNumber;
        _isLarge = isLarge;
        _tileSize = tileSize;
        _getPosture = getPosture ?? ((_, _) => SitMode.None);
        (_targetX, _targetY) = (_state.X, _state.Y);

        _sprite = new MapSprite(
            _state.SpriteOrGroup,
            tileSize,
            DrawLayer.Character,
            0,
            SpriteFlags.BottomAligned)
        {
            SelectionCallback = () => this
        };

        ArgumentNullException.ThrowIfNull(sceneObjects);
        sceneObjects.Add(_sprite);

        OnAsync<TalkTo2DEvent>(e => e.NpcNum == _npcNumber ? Talk() : AlbionTask.CompletedTask);
        OnAsync<TriggerPersonEvent>(e => e.NpcNum == _npcNumber ? e.Run(Exchange, BuildEvent(e.Type)) : AlbionTask.CompletedTask);
    }

    /// <summary>
    /// Scripts also lock, place and lead people who are switched off at that time, so that they are ready when they are switched on.
    /// Events don't reach anybody who is switched off.
    /// </summary>
    public void Apply(INpcEvent npcEvent)
    {
        switch (npcEvent)
        {
            case NpcJumpEvent e: _isStaged |= IsInScene; OnJump(e); break;
            case NpcMoveEvent e: _isStaged |= IsInScene; OnMove(e); break;
            case NpcTurnEvent e: OnTurn(e); break;
            case ChangeNpcMovementEvent e: _state.MovementType = e.Mode; break;
            case ChangeNpcSpriteEvent e: OnChangeIcon(e); break;
            case NpcLockEvent: FinishStep(); _isLocked = true; break;
            case NpcUnlockEvent: _isLocked = _isStaged = false; break;
        }
    }

    /// <summary>Other events also put people somewhere. Whoever stands in our picture afterwards is seen there</summary>
    bool IsInScene => TryResolve<IEventManager>().IsInScript();

    /// <summary>Somebody who is switched off can't be seen any more. His picture isn't one of his own parts, so it has to be told</summary>
    internal bool IsPresent
    {
        get => IsActive;
        set
        {
            if (!value && IsActive && _moveSettings != null && _offstage.Vanish(Around())) // Still to be seen on his way
            {
                IsActive = false;
                return;
            }

            if (value != IsActive)
                _offstage.Reset();
            IsActive = value;
            _sprite.IsActive = value && !IsHidden && !_offstage.IsHidden;
        }
    }

    void OnChangeIcon(ChangeNpcSpriteEvent e)
    {
        _state.SpriteOrGroup = e.SpriteOrGroup;
        _sprite.Id = e.SpriteOrGroup;
    }

    internal bool HasPath => _state.MovementType is NpcMovement.Waypoints or NpcMovement.Waypoints2;
    bool IsLedByScript => _isLocked || _scriptedMovePending;
    bool IsHidden => _state is { X: 0, Y: 0 }; // On its plan somebody can be somewhere else
    internal bool HasEvent => _state.EventIndex != EventNode.UnusedEventId;
    /// <summary>Can anything be done with him by hand, or is he like a picture?</summary>
    internal bool IsMonster => _state.Type is NpcType.Monster;
    internal bool IsPerson => _state.Type is NpcType.Party or NpcType.Npc;
    /// <summary>A monster or the like that sees the party. It is no use to lie down then</summary>
    internal bool IsWatching { get; private set; }
    /// <summary>He has only just come to this square, so he has already done what he does there</summary>
    internal bool IsOnNewSquare { get; set; }

    /// <summary>Does the picture of this person touch the square? The feet are on the lowest row</summary>
    internal bool Covers(int x, int y)
    {
        var position = new Vector2(_state.PixelX / _moveSettings.TileWidth, _state.PixelY / _moveSettings.TileHeight);
        var size = _isLarge ? LargeSize : SmallSize;
        return !IsHidden && x >= position.X && x < position.X + size.X && y <= position.Y && y > position.Y - size.Y;
    }

    /// <summary>The same for a point of the map, in pixels, and for the picture as large as it is drawn</summary>
    internal bool Covers(Vector2 point)
    {
        var size = _sprite.Size * _sprite.Scale;
        return _sprite.Scale > 1 && !IsHidden && _sprite.IsActive // In its own size the squares say everything
            && Math.Abs(point.X - _sprite.Position.X) <= size.X / 2
            && point.Y <= _sprite.Position.Y && point.Y > _sprite.Position.Y - size.Y;
    }

    protected override void Subscribed()
    {
        _moveSettings ??= new MovementSettings(_isLarge ? LargeSpriteAnimations.Frames : SmallSpriteAnimations.Frames)
        {
            TicksPerFrame = ReadVar(V.Game.NpcMovement.TicksPerFrame),
            TicksPerTile = (int)MathF.Round(ReadVar(V.Game.Time.FastTicksPerSecond) * GameTime.SecondsPerStep / ReadVar(GameTime.Speed(_isLarge ? MapType.TwoD : MapType.TwoDOutdoors))) // One square per step, whatever they are doing
        };

        // As fast as the party, twice as fast as they walk by themselves (Do_locked_NPC_2D)
        _scriptSettings ??= new MovementSettings(_moveSettings.Frames) { TicksPerFrame = _moveSettings.TicksPerFrame, TicksPerTile = _moveSettings.TicksPerTile / 2 };

        // Older saved games of ours don't say where somebody is going
        bool isNear(int x, int y) => Math.Abs(x - _state.X) <= 1 && Math.Abs(y - _state.Y) <= 1;
        if (!HasPath && (!isNear(_state.OldX, _state.OldY) || !isNear(_state.MoveToX, _state.MoveToY))) // The entries of a plan can be far apart
            StandStill();

        UpdatePosture();
        SyncSprite();
    }

    void StandStill() => (_state.OldX, _state.OldY, _state.MoveToX, _state.MoveToY) = (_state.X, _state.Y, _state.X, _state.Y);

    /// <summary>Where to go in the next 75 seconds</summary>
    /// <param name="stepOfDay">0 at midnight</param>
    /// <param name="peace">So many steps are left in which monsters leave the party alone</param>
    internal void BeginStep(int stepOfDay, int peace)
    {
        IsWatching = false;
        if (IsLedByScript)
            return;

        _state.HasTarget = false; // Only scripts need it

        if (HasPath)
        {
            FollowPath(stepOfDay);
            return;
        }

        (_state.X, _state.Y) = (_state.MoveToX, _state.MoveToY);
        StandStill();
        switch (_state.MovementType)
        {
            case NpcMovement.RandomWander: Stroll(); break;
            case NpcMovement.ChaseParty: Hunt(peace); break;
            default: UpdatePosture(); break;
        }
    }

    /// <param name="progress">How much of the 75 seconds is over, from 0 to 1</param>
    internal void Move(float progress)
    {
        if (IsLedByScript)
        {
            FollowScript();
            return;
        }

        var old = new Vector2(_state.PixelX, _state.PixelY);
        Place(progress);
        bool hasMoved = old != new Vector2(_state.PixelX, _state.PixelY);
        if (hasMoved || (_mapData.Flags & MapNpcFlags.Unk5) != 0)
            _state.MovementTick++;

        SyncSprite();
    }

    /// <summary>To the square where the step begins</summary>
    internal void Arrive()
    {
        if (!IsLedByScript)
            Place(0);
    }

    void Place(float progress)
    {
        if (_state is { OldX: 0, OldY: 0 } or { MoveToX: 0, MoveToY: 0 })
        {
            (_state.PixelX, _state.PixelY) = (0, 0);
        }
        else
        {
            _state.PixelX = _moveSettings.TileWidth * (_state.OldX + (_state.MoveToX - _state.OldX) * progress);
            _state.PixelY = _moveSettings.TileHeight * (_state.OldY + (_state.MoveToY - _state.OldY) * progress);
        }

        // Whoever goes to the west or north counts for the next square from the start, the others when they arrive
        _state.X = (ushort)(_state.PixelX / _moveSettings.TileWidth);
        _state.Y = (ushort)(_state.PixelY / _moveSettings.TileHeight);
    }

    void FollowScript()
    {
        // #90: a scripted NpcMove (OnMove) sets a relative target the NPC should walk to (e.g.
        // Christine approaching the party in the Toronto intro).
        if (Movement2D.Update(_state, _scriptSettings, null, (_targetX - _state.X, _targetY - _state.Y), _getDesiredDirectionDelegate, null))
            SyncSprite();

        if (!_state.HasTarget)
            _scriptedMovePending = false;

        StandStillAfterScript();
    }

    void StandStillAfterScript()
    {
        (_state.OldX, _state.OldY) = (_state.X, _state.Y);
        if (!_state.HasTarget)
            (_state.MoveToX, _state.MoveToY) = (_state.X, _state.Y);
        UpdatePosture();
    }

    // Whoever stands or passes by looks like the square wants it. Hunters and strollers know themselves whether they sit
    void UpdatePosture()
    {
        if (_state.MovementType is NpcMovement.ChaseParty or NpcMovement.RandomWander && !IsLedByScript)
            return;

        _state.Posture = _isLarge ? _getPosture(_state.MoveToX, _state.MoveToY) : SitMode.None;
    }

    void SyncSprite()
    {
        if (_moveSettings == null) // Has never been switched on
            return;

        // In a scene he can still be on his way out of our picture when he is already where the script wants him
        bool isActing = _offstage.IsActing;
        _sprite.IsActive = (IsActive || isActing) && !IsHidden && !_offstage.IsHidden;
        _sprite.Flags = _offstage.Opacity < 1 ? _sprite.Flags.SetOpacity(_offstage.Opacity) : _sprite.Flags & ~SpriteFlags.OpacityMask;
        var pos = (isActing ? _offstage.Shown : new Vector2(_state.PixelX, _state.PixelY)) / new Vector2(_moveSettings.TileWidth, _moveSettings.TileHeight);

        // The right half of a chair or a bench counts as its place too, but nobody sits across two of them
        if (_state.Posture is SitMode.NorthRight or SitMode.SouthRight)
            pos.X -= 1;

        if (_isLarge)
            pos += LargeTileOffset;

        _sprite.TilePosition = new Vector3(pos.X, pos.Y, _moveSettings.GetDepth(pos.Y));
        _sprite.Frame = _moveSettings.GetSpriteFrame(_offstage.State is Offstage.Stage.Leaving or Offstage.Stage.Coming ? _offstage.Walker : _state);
        _sprite.Scale = PeopleSizes.GetScale(ReadVar(V.User.Gameplay.PeopleSize), (SpriteId)_sprite.Id);
    }

    /// <summary>What he covers of the map, in pixels, when the script has him at this place</summary>
    MapArea GetArea(Vector2 place)
    {
        var size = _sprite.Size * _sprite.Scale;
        var feet = place + (_isLarge ? LargeTileOffset * new Vector2(_tileSize.X, _tileSize.Y) : Vector2.Zero);
        return new MapArea(feet - new Vector2(size.X / 2, size.Y), feet + new Vector2(size.X / 2, 0));
    }

    /// <summary>In the original. There all of them have their own size, and the edges of the pictures are empty</summary>
    internal MapArea GetOriginalArea(Vector2 place)
    {
        const int empty = 4;
        var feet = place + (_isLarge ? LargeTileOffset * new Vector2(_tileSize.X, _tileSize.Y) : Vector2.Zero);
        float half = MathF.Max(_sprite.Size.X / 2 - empty, 1);
        return new MapArea(feet - new Vector2(half, _sprite.Size.Y - empty), feet + new Vector2(half, 0));
    }

    Offstage.Surroundings Around() => new(
        TryResolve<IMapView>(),
        _state.NoClip ? null : TryResolve<IGround2D>(),
        GetArea,
        GetOriginalArea,
        TryResolve<IScreenFade>()?.IsDark == true,
        _tileSize.X * ReadVar(V.Game.Time.FastTicksPerSecond) / _scriptSettings.TicksPerTile);

    /// <summary>With every picture, also while the time stands still</summary>
    internal void UpdateOffstage(float seconds)
    {
        if (_isStaged && TryResolve<IEventManager>() is not { Contexts.Count: > 0 })
            _isStaged = false;

        if (_moveSettings == null || !_offstage.IsActing && (!IsActive || !_isStaged))
            return;

        _offstage.Update(seconds, new Vector2(_state.PixelX, _state.PixelY), _isStaged, Around());
        if (!IsActive && _offstage.IsHidden) // Switched off, and now he is gone for us as well
            _offstage.Reset();
        SyncSprite();
    }

    void OnTurn(NpcTurnEvent e)
    {
        _state.NpcMoveState.Direction = e.Direction;
        SyncSprite();
    }

    /// <summary>Whoever is on his way when a script takes him over still gets to the next square, and counts from there (Lock_NPC)</summary>
    void FinishStep()
    {
        if (IsLedByScript || _scriptSettings == null || _state is { OldX: 0, OldY: 0 } or { MoveToX: 0, MoveToY: 0 })
            return;

        var way = new Vector2(_state.MoveToX - _state.OldX, _state.MoveToY - _state.OldY);
        _state.HasTarget = way != Vector2.Zero;
        if (!_state.HasTarget)
            return;

        var done = new Vector2(_state.PixelX / _tileSize.X - _state.OldX, _state.PixelY / _tileSize.Y - _state.OldY).Length() / way.Length();
        (_state.X, _state.Y) = (_state.OldX, _state.OldY);
        _state.MovementTick = Math.Max(_state.MovementTick, _scriptSettings.TicksPerTile);
        _state.StartTick = _state.MovementTick - (int)(Math.Min(done, 1) * _scriptSettings.TicksPerTile);
        SetTarget(_state.MoveToX, _state.MoveToY);
    }

    void OnMove(NpcMoveEvent e)
    {
        FinishStep();
        Movement2D.StartScriptedStep(_state, e.X, e.Y);
        SetTarget(_state.X + e.X, _state.Y + e.Y);
        _scriptedMovePending = true; // #90: hold off the movement-type AI until this move completes
    }

    void OnJump(NpcJumpEvent e)
    {
        _state.X = (ushort)(e.X ?? _state.X);
        _state.Y = (ushort)(e.Y ?? _state.Y);
        _state.PixelX = _state.X * _tileSize.X;
        _state.PixelY = _state.Y * _tileSize.Y;
        _state.HasTarget = false;
        _scriptedMovePending = false;
        (_state.X2, _state.Y2) = (NpcMoveState.None, NpcMoveState.None);
        SetTarget(_state.X, _state.Y);
        StandStill();
        UpdatePosture();
        if (!_isStaged)
            _offstage.Reset();
        else if (_moveSettings != null)
            _offstage.Jump(new Vector2(_state.PixelX, _state.PixelY), Around());
        SyncSprite();
    }

    void SetTarget(int x, int y)
    {
        if (_targetX == x && _targetY == y)
            return;

        GameTrace.Log.SetNpcMoveTarget(_npcNumber, x, y);
        _targetX = x;
        _targetY = y;
    }

    NpcWaypoint EntryAt(int index)
    {
        _ground ??= Resolve<IGround2D>();
        return RoundTrip.At(_mapData.Waypoints, index, _ground.Width, _ground.Height);
    }

    /// <summary>Whoever is led by a script stays where he is</summary>
    internal void BeginTrip()
    {
        if (IsLedByScript || _mapData.Waypoints is not { Length: > 1 })
            return;

        RoundTrip.Begin(_state, EntryAt(0));
        UpdatePosture();
    }

    void FollowPath(int stepOfDay)
    {
        if (_mapData.Waypoints is not { Length: > 1 } path) // An event has given a plan to somebody who has none
        {
            StandStill();
            return;
        }

        int index = stepOfDay;
        if (_state.MovementType == NpcMovement.Waypoints2) // Doesn't depend on the time of day
        {
            index = _state.WaypointIndex;
            _state.WaypointIndex = (ushort)((index + 1) % path.Length);
        }

        var (from, to) = (EntryAt(index), EntryAt(index + 1));
        RoundTrip.SetWay(_state, from, to);
        if (from is { X: 0, Y: 0 } || to is { X: 0, Y: 0 })
            return;

        var direction = Walk2D.DirectionOf(to.X - from.X, to.Y - from.Y);
        if (direction != Direction.Unchanged)
            _state.FacingDirection = direction;

        if (_isLarge && _getPosture(from.X, from.Y) != _getPosture(to.X, to.Y)) // Sits down or gets up at once
            (_state.OldX, _state.OldY) = (to.X, to.Y);

        UpdatePosture();
    }

    void Stroll()
    {
        if (_state.StrollLength == 0 || !TakeStep(VectorOf(_state.Angle)))
        {
            // Any of the eight directions. The original prefers some turns to others, how much was not measured
            _state.Angle = (ushort)Resolve<IRandom>().Generate(8);
            _state.StrollLength = (ushort)(1 + Resolve<IRandom>().Generate(7));
            TakeStep(VectorOf(_state.Angle));
        }

        _state.StrollLength--;
    }

    static (int, int) VectorOf(int eighth) => (eighth % 8) switch
    {
        0 => (0, -1), 1 => (1, -1), 2 => (1, 0), 3 => (1, 1), 4 => (0, 1), 5 => (-1, 1), 6 => (-1, 0), _ => (-1, -1)
    };

    bool TakeStep((int X, int Y) wish)
    {
        var step = Walk2D.Try(Resolve<IGround2D>(), _state, wish.X, wish.Y);
        (_state.OldX, _state.OldY) = (_state.X, _state.Y);
        (_state.MoveToX, _state.MoveToY) = ((ushort)(_state.X + step.Dx), (ushort)(_state.Y + step.Dy));
        return step.IsPossible;
    }

    void Hunt(int peace)
    {
        var state = (ChaseState)_state.Unk29;
        if (PartySquare is not { } party || IsInScript || !CanSee(party))
        {
            if (state == ChaseState.Waiting)
                return;

            if (state != ChaseState.Strolling)
            {
                _state.Unk29 = (byte)ChaseState.Strolling;
                _state.StrollLength = 0;
            }

            if (peace == 0)
                Stroll();
            return;
        }

        IsWatching = _state.Type is NpcType.Monster or NpcType.Prop;
        if (state is ChaseState.Waiting or ChaseState.Strolling)
            state = ChaseState.Hunting;

        if (peace == 0)
        {
            bool isDetour = state != ChaseState.Hunting;
            if (isDetour && _state.StrollLength == 0)
                (state, isDetour) = (ChaseState.Hunting, false);

            var (dx, dy) = (party.X - _state.X, party.Y - _state.Y);
            var wish = state switch
            {
                ChaseState.AroundRight => (-dy, dx),
                ChaseState.AroundLeft => (dy, -dx),
                ChaseState.Backwards => (-dx, -dy),
                _ => (dx, dy)
            };

            if (TakeStep(wish))
            {
                // The original forgets the way around as soon as somebody has moved at all, so he goes to and fro in a corner
                if (ReadVar(V.User.Debug.OriginalFaults))
                    state = ChaseState.Hunting;
                else if (isDetour)
                    _state.StrollLength--;
            }
            else
            {
                (state, _state.StrollLength) = state switch
                {
                    ChaseState.Hunting => (ChaseState.AroundRight, (ushort)DetourLength),
                    ChaseState.AroundRight => (ChaseState.AroundLeft, (ushort)DetourLength),
                    ChaseState.AroundLeft => (ChaseState.Backwards, (ushort)RetreatLength),
                    _ when ReadVar(V.User.Debug.OriginalFaults) => (state, _state.StrollLength),
                    _ => (ChaseState.Hunting, (ushort)0)
                };
            }
        }

        _state.Unk29 = (byte)state;
    }

    (int X, int Y)? PartySquare => TryResolve<IMapManager>()?.Current?.PartyPosition;
    bool IsInScript => TryResolve<IEventManager>().IsInScript();

    bool CanSee((int X, int Y) party)
    {
        bool isLimited = TryResolve<IMapManager>()?.Current?.MapData?.RestMode is RestMode.RestEightHours or RestMode.RestUntilDawn; // Neither a town nor a house
        return !isLimited || (int)DistanceTo(new Vector2(party.X, party.Y)) <= SightOutdoors;
    }

    float DistanceTo(Vector2 party) => Vector2.Distance(party, new Vector2(_state.PixelX / _moveSettings.TileWidth, _state.PixelY / _moveSettings.TileHeight));

    /// <summary>What happens when he gets near the party or comes to another square</summary>
    internal void React(int peace)
    {
        if (IsMonster && !_isFighting && peace == 0 && !IsHidden && !IsInScript && TryResolve<IParty>()?.Leader?.GetPosition() is { } position)
        {
            // Two squares with large figures, one with small ones
            if (DistanceTo(new Vector2(position.X, position.Y)) < (_isLarge ? 2 : 1) + 1.0f / 16)
            {
                _ = Fight();
                return;
            }
        }

        if (_state.X == _state.X2 && _state.Y == _state.Y2)
            return;

        IsOnNewSquare = true;
        (_state.X2, _state.Y2) = (_state.X, _state.Y);
        if (IsHidden)
            return;

        if ((_mapData.Flags & MapNpcFlags.MoveA2) != 0)
            Raise(new NpcEnteredTileEvent(_npcNumber, _state.X, _state.Y));

        if (PartySquare == (_state.X, _state.Y) && BuildEvent(TriggerType.Normal) is { } e)
            Raise(e);
    }

    async AlbionTask Fight()
    {
        _isFighting = true;
        await WithFrozenClock(this, static async x =>
        {
            await x.FaceParty();
            if (x.Exchange != null)
                await x.RaiseA(new ShowMessageEvent(Base.SystemText.Misc_Attack));
        });

        if (Exchange == null) // Another game was loaded in the meantime
            return;

        // Some of them have the mark of people with a single sentence as well, so their number was taken for that of a text
        var group = new MonsterGroupId(AssetType.MonsterGroup, _state.Id.Id);
        bool isBeaten = await MonsterEncounter.Begin(Exchange, this, group, _state.Id);
        _isFighting = false;
        if (isBeaten)
            Raise(new NpcOffEvent(_npcNumber));
        else // Whoever has fled has a head start before all of them
            Raise(new MonstersPauseEvent());
    }

    /// <summary>He and the leader of the party turn to each other, a quarter with each picture</summary>
    async AlbionTask FaceParty()
    {
        for (int i = 0; i < 4; i++) // Half a turn takes two
        {
            if (TryResolve<IMapManager>()?.Current is not { } map)
                return;

            var party = map.PartyPosition;
            var partyDirection = TurnTowards(map.PartyDirection, _state.X - party.X, _state.Y - party.Y);
            var direction = _state.Posture == SitMode.None ? TurnTowards(_state.FacingDirection, party.X - _state.X, party.Y - _state.Y) : _state.FacingDirection;
            if (partyDirection == map.PartyDirection && direction == _state.FacingDirection)
                return;

            _state.FacingDirection = direction;
            SyncSprite();
            if (partyDirection != map.PartyDirection)
                Raise(new PartyTurnEvent(partyDirection));

            await RaiseA(new WallClockTimerEvent(SecondsPerPicture));
        }
    }

    /// <summary>The next quarter turn of somebody who looks for somebody else, <paramref name="dx"/> and <paramref name="dy"/> squares away</summary>
    public static Direction TurnTowards(Direction now, int dx, int dy)
    {
        var goal = Math.Abs(dx) > Math.Abs(dy)
            ? dx > 0 ? Direction.East : Direction.West
            : dy > 0 ? Direction.South : Direction.North;

        if (Math.Abs((int)goal - (int)now) != 2)
            return goal;

        return goal is Direction.North or Direction.South
            ? dx > 0 ? Direction.East : Direction.West
            : dy > 0 ? Direction.South : Direction.North;
    }

    /// <summary>His own event, if he has one for this deed</summary>
    internal TriggerChainEvent BuildEvent(TriggerType type) =>
        HasEvent && (_state.Triggers & type.ToBitField()) != 0
            ? new TriggerChainEvent(_state.EventSet, _state.EventIndex, new EventSource(_state.Id, type))
            : null;

    /// <summary>What happens when the party speaks to him, or null</summary>
    internal IEvent BuildInteractionEvent() =>
        HasEvent
            ? new TriggerChainEvent(_state.EventSet, _state.EventIndex, new EventSource(_state.Id, TriggerType.TalkTo))
            : Map3D.SelectionHandler3D.BuildNpcInteraction(_state, Assets);

    AlbionTask Talk() => WithFrozenClock(this, static async x =>
    {
        if (x.HasEvent)
        {
            await x.RaiseA(x.BuildInteractionEvent());
            return;
        }

        if (x._state.Posture is SitMode.Sleep or SitMode.Sleep2)
        {
            x.Raise(new DescriptionTextEvent(x.Resolve<Text.ITextFormatter>().Format(Base.SystemText.MapPopup_ThisPersonIsAsleep)));
            return;
        }

        if (x.BuildInteractionEvent() is not { } talk)
            return;

        await x.FaceParty();
        if (x.Exchange != null) // Another game could have been loaded
            await x.RaiseA(talk);
    });
}
