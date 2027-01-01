using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>
/// Everybody who is on a 2D map. All of them take their steps at the same time, once in 75 seconds of the game (Handle_2D_NPCs).
/// </summary>
class NpcManager2D : Component
{
    const int StepsPerDay = 24 * 3600 / GameTime.SecondsPerStep;
    const long TicksPerStep = GameTime.SecondsPerStep * TimeSpan.TicksPerSecond;
    readonly LogicalMap2D _logicalMap;
    readonly Container _sceneObjects;
    readonly Npc2D[] _npcs;
    long _step; // The one that everybody is taking
    bool _isArriving; // Not all of them have looked yet what there is where the step begins

    public NpcManager2D(LogicalMap2D logicalMap2D, Container sceneObjects)
    {
        _logicalMap = logicalMap2D ?? throw new ArgumentNullException(nameof(logicalMap2D));
        _sceneObjects = sceneObjects;
        _npcs = new Npc2D[_logicalMap.Npcs.Count];

        On<FastClockEvent>(_ => Update());
        On<EngineUpdateEvent>(e =>
        {
            foreach (var npc in _npcs)
                npc?.UpdateOffstage(e.DeltaSeconds);
        });
        After<ModifyNpcOffEvent>(e => UpdateNpcStatus(e.NpcNum));
        After<NpcOffEvent>(e => UpdateNpcStatus(e.NpcNum));
        After<NpcOnEvent>(e => UpdateNpcStatus(e.NpcNum));

        On<NpcJumpEvent>(DispatchNpcEvent);
        On<NpcLockEvent>(DispatchNpcEvent);
        On<NpcMoveEvent>(DispatchNpcEvent);
        On<NpcTurnEvent>(DispatchNpcEvent);
        On<NpcUnlockEvent>(DispatchNpcEvent);
        On<ReleaseNpcsEvent>(_ =>
        {
            for (int i = 0; i < _npcs.Length; i++)
                if (_npcs[i] != null)
                    DispatchNpcEvent(new NpcUnlockEvent((byte)i));
        });
        // NPC morph events apply live via the NPC component AND are recorded in the
        // map-change collection so they replay when the map is re-entered (previously
        // they were lost on map change — scripts that morph NPCs only worked until
        // the player left the map).
        On<ChangeNpcMovementEvent>(e =>
        {
            DispatchNpcEvent(e);
            RecordNpcChange(e.NpcNum, IconChangeType.NpcMovement, (ushort)e.Mode, e.Scope);
        });
        On<ChangeNpcSpriteEvent>(e =>
        {
            DispatchNpcEvent(e);
            int disk = e.SpriteOrGroup.ToDisk(AssetMapping.Global);
            if (disk is >= 0 and <= ushort.MaxValue)
                RecordNpcChange(e.NpcNum, IconChangeType.NpcSprite, (ushort)disk, e.Scope);
        });
    }

    /// <summary>A monster or the like sees the party</summary>
    public bool IsPartyWatched => _npcs.Any(x => x is { IsActive: true, IsWatching: true });

    void Update()
    {
        if (Exchange == null) // Removed by somebody who has heard of the tick before
            return;

        var state = Resolve<IGameState>();
        var time = state.Time;
        int pause = state.MonsterPause;
        long now = time.Ticks / TicksPerStep;
        foreach (var npc in _npcs)
            if (npc != null && !_isArriving) // Otherwise it is still the same moment
                npc.IsOnNewSquare = false; // Of all of them, before the first one looks who stands where he comes to

        // While somebody plays, the clock never skips a step. When it was set, or after a rest, it is a single step all the same: nobody runs through
        // all that he would have done meanwhile, and those with a daily plan are at once where they have to be at the new time
        if (now != _step)
        {
            _step = now;
            foreach (var npc in _npcs)
                if (npc is { IsActive: true })
                    npc.BeginStep(StepOfDay(now), pause);

            // At first everybody is exactly where the last step has led him, as in the original, where a picture always falls on that moment.
            // Whoever comes to a square from the west or north and leaves it to the west or north is there at no other time, see Npc2D.Place
            foreach (var npc in _npcs)
                if (npc is { IsActive: true })
                    npc.Arrive();
            _isArriving = true;
        }

        // When one of them begins a talk or a fight, it is the turn of the others as soon as the clock runs again, and nobody goes on before. Whoever has had his turn doesn't get another
        if (_isArriving)
        {
            if (!React(pause))
                return;
            _isArriving = false;
        }

        float progress = (float)(time.Ticks % TicksPerStep) / TicksPerStep;
        foreach (var npc in _npcs)
            if (npc is { IsActive: true })
                npc.Move(progress);

        React(pause);
    }

    /// <returns>False when a fight or a talk has begun, or the map is over. The others have to wait</returns>
    bool React(int pause)
    {
        foreach (var npc in _npcs)
        {
            if (!IsSubscribed || !Resolve<IClock>().IsRunning)
                return false;

            if (npc is { IsActive: true })
                npc.React(pause);
        }

        return IsSubscribed && Resolve<IClock>().IsRunning;
    }

    static int StepOfDay(long step) => (int)(step % StepsPerDay);

    /// <summary>The party isn't meant here</summary>
    public bool IsSomebodyAt(int x, int y, IMovementState except)
    {
        foreach (var npc in _npcs)
            if (npc is { IsActive: true } && npc.State.X == x && npc.State.Y == y && npc.State != except)
                return true;
        return false;
    }

    /// <summary>The event of somebody who stands on this square. Those who have just come there have taken care of it themselves</summary>
    public TriggerChainEvent GetEventAt(int x, int y, TriggerType type)
    {
        foreach (var npc in _npcs)
            if (npc is { IsActive: true, IsMonster: false, IsOnNewSquare: false } && npc.State.X == x && npc.State.Y == y && npc.BuildEvent(type) is { } e
                && !Resolve<IGameState>().IsChainDisabled(_logicalMap.Id, _logicalMap.Events.GetChainForEvent(e.EntryPoint)))
                return e;
        return null;
    }

    /// <summary>Whoever can be seen there, the one in front if there are several</summary>
    /// <param name="point">The same place in pixels, if it is known: a large figure can also be seen a little beside its squares</param>
    public Npc2D FindPerson(int x, int y, Vector2? point = null) => _npcs
        .Where(npc => npc is { IsActive: true } && npc.State.Type != NpcType.Prop && (npc.Covers(x, y) || point is { } p && npc.Covers(p)))
        .MaxBy(npc => npc.State.PixelY);

    void RecordNpcChange(byte npcNum, IconChangeType type, ushort value, EventScope scope)
    {
        bool temp = scope is EventScope.AbsTemp or EventScope.RelTemp;
        _logicalMap.Modify(npcNum, 0, type, temp, ChangeIconLayers.None, value);
    }

    void ApplyNpcChange(NpcState state, IconChangeType type, ushort value)
    {
        switch (type)
        {
            case IconChangeType.NpcMovement:
                state.MovementType = (NpcMovement)value;
                break;
            case IconChangeType.NpcSprite:
                state.SpriteOrGroup = _logicalMap.UseSmallSprites
                    ? SpriteId.FromDisk(AssetType.NpcSmallGfx, value, AssetMapping.Global)
                    : SpriteId.FromDisk(AssetType.NpcLargeGfx, value, AssetMapping.Global);
                break;
        }
    }

    void UpdateNpcStatus(byte npcNum)
    {
        if (npcNum >= _npcs.Length)
            return;

        var game = Resolve<IGameState>();
        bool active = !game.IsNpcDisabled(MapId.None, npcNum);
        // The Npc2D entity is only built for in-use NPC slots (see Subscribed), and a map's
        // MapInit chain can fire modify_npc_off for an unused/not-yet-built slot — so both the
        // entity and the saved state may be null here. Guard rather than NRE during map load.
        if (_npcs[npcNum] != null)
        {
            bool appears = active && !_npcs[npcNum].IsActive;
            _npcs[npcNum].IsPresent = active;
            if (appears)
                StartPath(_npcs[npcNum], true);
        }
        if (npcNum < game.Npcs.Count && game.Npcs[npcNum] != null)
            game.Npcs[npcNum].WasActive = (ushort)(active ? 1 : 0);
    }

    protected override void Subscribed()
    {
        var game = Resolve<IGameState>();
        bool initialise = game.MapIdForNpcs != _logicalMap.Id;
        _step = game.Time.Ticks / TicksPerStep;

        for (var index = 0; index < _logicalMap.Npcs.Count; index++)
        {
            var npc = _logicalMap.Npcs[index];
            var state = game.Npcs[index];
            if (state == null)
            {
                state = new NpcState();
                game.Npcs[index] = state;
            }

            if (initialise)
                InitialiseState(npc, state, !game.IsNpcDisabled(_logicalMap.Id, (byte)index), _logicalMap.TileSize, (byte)index);
            SetLinks(npc, state, _logicalMap.Events);
        }

        // Re-apply persisted NPC sprite/movement changes (change_npc_* map events) on
        // top of the freshly initialised states, before the NPC entities are built.
        if (initialise)
        {
            foreach (var (npcNum, type, value) in _logicalMap.NpcChanges)
            {
                if (npcNum < game.Npcs.Count && game.Npcs[npcNum] != null)
                    ApplyNpcChange(game.Npcs[npcNum], type, value);
            }
        }

        for (var index = 0; index < _logicalMap.Npcs.Count; index++)
        {
            var npc = _logicalMap.Npcs[index];
            if (npc.IsUnused)
                continue;

            bool isDisabled = game.IsNpcDisabled(_logicalMap.Id, (byte)index);

            // Re-key the NPC sprite to THIS map's gfx set. The save serdes (SavedGame.cs) hardcodes
            // MapType.TwoD, so a save made on an outdoor map restores every NPC as NpcLargeGfx —
            // oversized (32x48 vs 16x32) and the wrong sprite. Small/large gfx are parallel (same
            // numeric id), so swap the asset type to match the live map's UseSmallSprites.
            var st = game.Npcs[index];
            if (st != null && (st.SpriteOrGroup.Type == AssetType.NpcLargeGfx || st.SpriteOrGroup.Type == AssetType.NpcSmallGfx))
            {
                var want = _logicalMap.UseSmallSprites ? AssetType.NpcSmallGfx : AssetType.NpcLargeGfx;
                if (st.SpriteOrGroup.Type != want)
                    st.SpriteOrGroup = new AssetId(want, st.SpriteOrGroup.Id);
            }

            _npcs[index] = new Npc2D(
                _sceneObjects,
                game.Npcs[index],
                npc,
                (byte)index,
                !_logicalMap.UseSmallSprites,
                new Vector3(_logicalMap.TileSize, 1),
                GetSitMode)
            {
                IsPresent = !isDisabled
            };

            AttachChild(_npcs[index]);
            StartPath(_npcs[index], initialise);
        }

        game.MapIdForNpcs = _logicalMap.Id;
    }

    // Those with a plan are at once where they have to be, those on a round trip stand at its beginning until the next step
    void StartPath(Npc2D npc, bool begins)
    {
        if (!npc.HasPath)
            return;

        var time = Resolve<IGameState>().Time;
        if (npc.State.MovementType == NpcMovement.Waypoints)
            npc.BeginStep(StepOfDay(time.Ticks / TicksPerStep), 0);
        else if (begins)
            npc.BeginTrip();

        if (npc.IsActive)
            npc.Move((float)(time.Ticks % TicksPerStep) / TicksPerStep);
    }

    /// <summary>
    /// Sit/sleep pose for a tile: the overlay's sit flags win, then the underlay's —
    /// NPCs whose waypoint parks them on a chair/bed tile use the matching pose.
    /// </summary>
    SitMode GetSitMode(int x, int y)
    {
        var overlay = _logicalMap.GetOverlay(x, y);
        if (overlay != null && overlay.SitMode != SitMode.None)
            return overlay.SitMode;
        return _logicalMap.GetUnderlay(x, y)?.SitMode ?? SitMode.None;
    }

    /// <summary>
    /// What leads to the data of the map. Needed after loading a game as well: the events aren't in the file, only the
    /// number of the first one, and in older saved games of ours the walk is missing.
    /// </summary>
    internal static void SetLinks(MapNpc npc, NpcState state, IEventSet mapEvents)
    {
        state.EventSet = mapEvents;
        if (npc.WaypointOffset != 0) // Maps that don't come from a file of the original don't have it
            state.WaypointDataOffset = npc.WaypointOffset;
    }

    internal static void InitialiseState(MapNpc npc, NpcState state, bool active, Vector2 tileSize, byte number)
    {
        state.Id = npc.Id;
        state.SpriteOrGroup = npc.SpriteOrGroup;
        state.Type = npc.Type;
        state.NoClip = (npc.Flags & MapNpcFlags.NoClip) != 0;
        state.Sound = npc.Sound;
        state.ActiveSfx0 = 0xffff;
        state.ActiveSfx1 = 0xffff;
        state.ActiveSfx2 = 0xffff;
        state.ActiveSfx3 = 0xffff;
        state.Triggers = npc.Triggers;
        state.EventIndex = npc.EventIndex;

        state.MovementType = npc.Movement;
        state.WasActive = (ushort)(active ? 1 : 0);
        state.Flags =
            // Only SimpleMsg drives behaviour here. RE 5D: the other MapNpc flag bits are
            // motion/icon metadata (non-behavioral) except 0x40 = collision class 1, which
            // is handled via NpcState.NoClip — so no further mapping is needed.
            (npc.Flags & MapNpcFlags.SimpleMsg) != 0 ? NpcFlags.SimpleMsg : 0
            ;

        state.Unk1A = 0;
        state.Unk1B = 0;
        state.Unk1D = 0;
        state.WaypointDataOffset = 0; // See SetLinks
        state.StrollLength = 0;
        state.Angle = 0;
        state.WaypointIndex = 0;
        state.Unk29 = 0;
        state.X = npc.Waypoints[0].X;
        state.Y = npc.Waypoints[0].Y;
        state.X2 = NpcMoveState.None; // He comes to his first square
        state.Y2 = NpcMoveState.None;
        state.PixelX = state.X * tileSize.X;
        state.PixelY = state.Y * tileSize.Y;
        state.PixelDeltaX = 0;
        state.PixelDeltaY = 0;
        state.Unk42 = 0;
        state.OldX = state.X; // The original goes on walking from here to MoveToX, MoveToY after loading
        state.OldY = state.Y;
        state.MoveToX = state.X;
        state.MoveToY = state.Y;
        state.Unk4C = 0;
        state.Unk4E = 0;
        state.Unk50 = 0;
        state.Unk51 = 0;
        state.Unk52 = 0;
        state.Unk53 = 0;
        state.Unk54 = 0;
        state.Unk56 = 0;
        state.Unk58 = 0;
        state.GfxWidth = 0;
        state.GfxHeight = 0;
        state.Unk5EGfxRelated = 0;
        state.GfxAlloc = 0;
        state.Unk64 = 0;
        state.Unk65 = 0;
        state.Unk66 = 0;
        state.NpcMoveState.Reset();
        state.FacingDirection = npc.Movement is NpcMovement.Waypoints or NpcMovement.Waypoints2 ? Direction.North : Direction.South;
        state.NpcMoveState.TravelMode = (ushort)state.TravelMode;
        state.NpcMoveState.Number = number;
    }

    protected override void Unsubscribed() => RemoveAllChildren();

    void DispatchNpcEvent(INpcEvent npcEvent)
    {
        if (npcEvent.NpcNum >= _npcs.Length) // MAP-01: == Length indexed one past the end and crashed
            return;

        var npc = _npcs[npcEvent.NpcNum];
        if (npc == null)
        {
            ApiUtil.Assert($"Tried to send event {npcEvent} to NPC {npcEvent.NpcNum}, but no such NPC exists!");
            return;
        }

        npc.Apply(npcEvent);
    }
}