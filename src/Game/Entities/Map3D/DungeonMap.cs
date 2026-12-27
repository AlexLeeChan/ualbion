using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Entities.Map3D;

public class DungeonMap : GameComponent, IMap
{
    readonly MapData3D _mapData;
    readonly ICamera _camera;
    readonly Container _sceneObjects;
    LabyrinthData _labyrinthData;
    LogicalMap3D _logicalMap;
    Automapper _automap;
    (int X, int Y)? _jumpGoal; // Where the last teleport led, until the party arrives
    bool _isArriving = true;
    TilemapRequest _tilemapProperties;
    readonly Dictionary<int, Npc3D> _npc3ds = [];
    readonly Dictionary<(int X, int Y), List<MapObject>> _things = [];
    float _backgroundRed;
    float _backgroundGreen;
    float _backgroundBlue;
    ISkybox _skybox;
    UsableFields _usableFields;
    MapRenderable3D _renderable;
    Background _background;

    public DungeonMap(MapId mapId, MapData3D mapData, ICamera camera)
    {
        MapId = mapId;
        _mapData = mapData ?? throw new ArgumentNullException(nameof(mapData));
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _sceneObjects = new($"MapObjects_{mapId}");

        OnAsync<TriggerMapTileEvent>(TileTriggered);
        OnAsync<MapInitEvent>(e =>
        {
            _isArriving = !e.IsSavedGame;
            return e.IsSavedGame ? AlbionTask.CompletedTask : FireEventChains(TriggerType.MapInit, true);
        });
        OnAsync<StepElapsedEvent>(_ => OnStep());
        OnAsync<HourElapsedEvent>(_ => FireEventChains(TriggerType.EveryHour, false));
        OnAsync<DayElapsedEvent>(_ => FireEventChains(TriggerType.EveryDay, false));
        On<PartyChangedEvent>(_ => TellWhereTheyAre());
        On<PartyJumpEvent>(e => _jumpGoal = (e.X, e.Y));
        OnAsync<PlayerEnteredTileEvent>(OnPlayerEnteredTile);
        On<NpcEnteredTileEvent>(OnNpcEnteredTile);
        On<ChangeNpcMovementEvent>(OnChangeNpcMovement);
        On<ChangeNpcSpriteEvent>(OnChangeNpcSprite);
        On<ChangeIconEvent>(ChangeIcon);
        On<PicturesInUseEvent>(e =>
        {
            if (_labyrinthData == null)
                return;

            foreach (var wall in _labyrinthData.Walls.Where(x => x != null))
                foreach (var id in wall.Overlays.Select(x => (AssetId)x.SpriteId).Prepend(wall.SpriteId))
                    e.Ids.Add(id);
            foreach (var floor in _labyrinthData.FloorAndCeilings.Where(x => x != null)) e.Ids.Add((AssetId)floor.SpriteId);
            foreach (var thing in _labyrinthData.Objects.Where(x => x != null)) e.Ids.Add((AssetId)thing.Id);
            e.Ids.Add((AssetId)_labyrinthData.BackgroundId);
            if (e.IsAnnounced) MapPictures.AddFights(e, _mapData, Assets);
        });
        On<PrepareMapPicturesEvent>(_ =>
        {
            if (TryResolve<IPictureStore>() is { } store && TryResolve<IModApplier>() is { } mods)
                _renderable?.PrepareOther(store, mods);
        });
        On<PicturesChangedEvent>(_ =>
        {
            _renderable?.ExchangePictures();
            BuildSky();
        });
        // On<UnloadMapEvent>(_ => Unload());
    }

    // Wall/floor/ceiling changes (levers, pressure plates → portcullis/wall-dissolve in
    // Drinno/Kounos/Kenget Kamulos/Toronto). 2D had this; 3D did not, so those chains were
    // silent no-ops — a physical hard-stop (gap-audit §2). LogicalMap3D.ChangeWall/Floor/
    // Ceiling already exist and Collider3D reads passability live, so this handler is the
    // only missing link. Same logic as FlatMap.ChangeIcon.
    void ChangeIcon(ChangeIconEvent e)
    {
        if (_logicalMap == null)
            return;

        var context = (EventContext)Context;
        bool relative = e.Scope is EventScope.RelPerm or EventScope.RelTemp;
        bool temp = e.Scope is EventScope.AbsTemp or EventScope.RelTemp;

        if (relative && context.Source.AssetId.Type != AssetType.Map)
        {
            ApiUtil.Assert($"Event {e} must be triggered from a map event if using relative coordinates");
            return;
        }

        byte x = relative ? (byte)(e.X + context.Source.X) : (byte)e.X;
        byte y = relative ? (byte)(e.Y + context.Source.Y) : (byte)e.Y;
        _logicalMap.Modify(x, y, e.ChangeType, temp, e.Layers, e.Value, e.MapId);
    }

    AlbionTask OnPlayerEnteredTile(PlayerEnteredTileEvent e)
    {
        bool hasJumped = !_isArriving && _jumpGoal == (e.X, e.Y);
        _isArriving = false;
        _jumpGoal = null;

        if (!hasJumped) // Somebody who was only moved around doesn't look around until his next step
        {
            _automap?.LookAround();
            NotePoint(e.X, e.Y);
        }

        return TriggerField(e.X, e.Y);
    }

    // The original goes on in steps of 75 seconds. With each of them everything happens again that happens to somebody who enters
    // the field of the party, e.g. in a fire (Next_step)
    async AlbionTask OnStep()
    {
        if (_logicalMap == null || Resolve<IEventManager>().Contexts.Count > 0)
            return;

        await FireEventChains(TriggerType.EveryStep, false);
        if (IsSubscribed && _automap != null && Resolve<IEventManager>().Contexts.Count == 0) // Otherwise the party has left
            await TriggerField(_automap.PartyTile.X, _automap.PartyTile.Y);
    }

    // The points one can travel to on the automap, and by magic (Check_for_new_goto_points)
    void NotePoint(int x, int y)
    {
        var state = TryResolve<IGameState>();
        var point = _mapData.Automap?.Find(p => p.X == x && p.Y == y);
        if (state == null || point == null || state.IsAutomapMarkerFound(point.MarkerId))
            return;

        state.SetAutomapMarkerFound(point.MarkerId);
        if (TryResolve<ITextFormatter>() is { } formatter)
            Raise(new DescriptionTextEvent(formatter.Format(Base.SystemText.Misc_PointHasBeenMarked)));
    }

    /// <summary>
    /// The event of somebody who stands on this field, he comes before the field itself (Search_triggered_NPC_event). Those who have just
    /// come there have taken care of it themselves
    /// </summary>
    TriggerChainEvent GetEventAt(int x, int y, TriggerType type)
    {
        foreach (var npc in _npc3ds.OrderBy(pair => pair.Key).Select(pair => pair.Value))
            if (!npc.IsOnNewSquare && npc.Tile == (x, y) && npc.FindEvent(type) is { } e
                && TryResolve<IGameState>()?.IsChainDisabled(MapId, _mapData.GetChainForEvent(e.EntryPoint)) != true)
                return e;

        return null;
    }

    // Somebody walks onto a pressure plate or the like, or meets somebody else, e.g. one ball of fire another one
    void OnNpcEnteredTile(NpcEnteredTileEvent e)
    {
        if (GetEventAt(e.X, e.Y, TriggerType.Npc) is { } somebody)
        {
            Raise(new TriggerChainEvent(somebody.EventSet, somebody.EntryPoint, new EventSource(_mapData.Id, TriggerType.Npc, e.X, e.Y) { NpcNumber = e.NpcNum }));
            return;
        }

        var zone = _logicalMap?.GetOffsetZone(e.X, e.Y);
        if (zone?.Node != null && (zone.Trigger & TriggerTypes.Npc) != 0)
            Raise(new TriggerChainEvent(_mapData, zone.EventIndex, new EventSource(_mapData.Id, TriggerType.Npc, zone.X, zone.Y) { NpcNumber = e.NpcNum }));
    }

    // Tile-scoped Normal-trigger event chain. Somebody who stands there comes first
    AlbionTask TriggerField(int x, int y)
    {
        if (GetEventAt(x, y, TriggerType.Normal) is { } somebody)
        {
            Raise(somebody);
            return AlbionTask.CompletedTask;
        }

        var zone = _logicalMap?.GetOffsetZone(x, y);
        if (zone?.Node == null)
            return AlbionTask.CompletedTask;

        if ((zone.Trigger & TriggerTypes.Normal) == 0)
            return AlbionTask.CompletedTask;

        var source = new EventSource(_mapData.Id, TriggerType.Normal, zone.X, zone.Y);
        return RaiseA(new TriggerChainEvent(_mapData, zone.EventIndex, source));
    }

    public override string ToString() => $"DungeonMap:{MapId} TileSize: {TileSize}";
    public MapId MapId { get; }
    public MapType MapType => MapType.ThreeD;
    public IMapData MapData => _mapData;
    public bool IsPartyWatched => _npc3ds.Values.Any(x => x is { IsPresent: true, IsWatching: true });
    public Direction PartyDirection => Facing.FromLookDirection(_camera.LookDirection);
    public (int X, int Y) PartyPosition => ((int)MathF.Floor(_camera.Position.X / TileSize.X), (int)MathF.Floor(_camera.Position.Z / TileSize.Z));

    // The original keeps the exact place, the angle and the horizon in its saved games, and doesn't look at the field when it loads one
    public View3DState SaveView() => _camera is DungeonCamera eyes
        ? View3DState.Build(new Vector2(eyes.Position.X / TileSize.X, eyes.Position.Z / TileSize.Z), eyes.Yaw, eyes.Horizon, _mapData.Height - 1, (int)TileSize.X)
        : null;

    /// <summary>Does nothing when it doesn't belong to the field where the party is</summary>
    public void RestoreView(View3DState view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var (position, yaw, horizon) = view.GetPlace(_mapData.Height - 1, (int)TileSize.X);
        if (_camera is not DungeonCamera eyes || ((int)position.X, (int)position.Y) != PartyPosition)
            return;

        eyes.Position = new Vector3(position.X * TileSize.X, eyes.Position.Y, position.Y * TileSize.Z);
        eyes.Yaw = yaw;
        eyes.Horizon = horizon;
    }

    public Vector3 TileSize => _labyrinthData?.TileSize ?? Vector3.One * 512;
    public float BaseCameraHeight => Math.Clamp(DungeonCamera.EyeHeight, TileSize.Y / 32, TileSize.Y - TileSize.Y / 32);

    void Setup(IGameState state)
    {
        _labyrinthData = Assets.LoadLabyrinthData(_mapData.LabDataId);
        if (_labyrinthData == null)
            return;

        // AttachChild (not bare new) so the map is part of the component tree and its Subscribed()
        // runs — that's where LogicalMap replays persisted Perm/Temp changes (#95). FlatMap (2D)
        // already does this; DungeonMap didn't, so 3D wall/floor/ceiling changes (opened doors,
        // dissolved walls) were never re-applied on map re-entry.
        _logicalMap = AttachChild(new LogicalMap3D(_mapData, _labyrinthData, state.TemporaryMapChanges, state.PermanentMapChanges));

        var properties = new TilemapRequest
        {
            Id = MapId,
            Width = (uint)_logicalMap.Width,
            Scale = _labyrinthData.TileSize,
            Origin = _labyrinthData.TileSize / 2, // The tiles are centred on it, field (x, y) goes from x to x + 1
            HorizontalSpacing = _labyrinthData.TileSize * Vector3.UnitX,
            VerticalSpacing = _labyrinthData.TileSize * Vector3.UnitZ,
            AmbientLightLevel = _labyrinthData.Lighting,
            FogColor = _labyrinthData.FogColor,
            ObjectYScaling = _labyrinthData.ObjectYScaling,
            Pipeline = DungeonTilemapPipeline.Normal,
            SmoothTextures = ReadVar(V.Game.Graphics.SmoothDungeonTextures) // #34: opt-in, default off = vanilla
        };

        if (_camera is DungeonCamera eyes)
        {
            eyes.Horizon = (short)_labyrinthData.CameraHeight; // Where the party looks when it arrives
            Raise(new CameraPlanesEvent(DungeonCamera.NearestDistance, _labyrinthData.MaxVisibleTiles * _labyrinthData.EffectiveWallWidth));
        }

        // These belong to the scene so we don't render when in menus etc
        var renderable = _renderable = new MapRenderable3D(_logicalMap, _labyrinthData, properties);
        var selection = new Selection3D();
        _sceneObjects.Add(renderable);
        _usableFields = AttachChild(new UsableFields(_logicalMap, _npc3ds, (x, y, isUsable) =>
        {
            renderable.Highlight(x, y, isUsable && _logicalMap.GetObject(x, y) == null);
            foreach (var thing in _things.GetValueOrDefault((x, y), []))
                thing.IsHighlighted = isUsable;
        }));
        _sceneObjects.Add(selection);
        var bodies = AttachChild(new NpcBodyCollider3D(_npc3ds, _labyrinthData));
        _sceneObjects.Add(new SelectionHandler3D(_logicalMap, bodies));
        _automap = AttachChild(new Automapper(_logicalMap, _mapData, _camera));
        _sceneObjects.Add(_automap.Minimap);

        AttachChild(new ScriptManager());
        AttachChild(new Collider3D(_logicalMap));
        AttachChild(new Movement3D(_camera));
        AttachChild(new PartyGoto3D()); // party_goto: harness organic-walk (BFS over the collision grid)
        AttachChild(new NpcManager3D(_npc3ds));

        BuildSky();
        var palette = Assets.LoadPalette(_logicalMap.PaletteId);
        uint backgroundColour = palette.GetPaletteAtTime(0)[_labyrinthData.BackgroundColour];
        // MAP-04: >> binds tighter than &, so without parens green/blue both read the red byte
        // (0xff00>>8 == 0xff). Parenthesise the masks.
        _backgroundRed = (backgroundColour & 0xff) / 255.0f;
        _backgroundGreen = ((backgroundColour & 0xff00) >> 8) / 255.0f;
        _backgroundBlue = ((backgroundColour & 0xff0000) >> 16) / 255.0f;

        // Raise(new LogEvent(LogEvent.Level.Info, $"WallHeight: {_labyrinthData.WallHeight} MaxObj: {maxObjectHeightRaw} EffWallWidth: {_labyrinthData.EffectiveWallWidth}"));

        var game = Resolve<IGameState>();
        _tilemapProperties = properties;
        bool initialiseNpcState = game.MapIdForNpcs != MapId;
        if (initialiseNpcState)
        {
            for (int i = 0; i < _logicalMap.Npcs.Count; i++)
            {
                var npc = _logicalMap.Npcs[i];
                var npcState = game.Npcs[i];
                if (npcState == null)
                {
                    npcState = new UAlbion.Formats.Assets.Save.NpcState();
                    game.Npcs[i] = npcState;
                }
                NpcManager2D.InitialiseState(npc, npcState, !game.IsNpcDisabled(MapId, (byte)i), Vector2.One, (byte)i);
                (npcState.PixelX, npcState.PixelY) = (0, 0); // Something else in 3D, see Npc3D
            }

            // Re-apply persisted NPC morphs (change_npc_* map events) before building.
            foreach (var (npcNum, type, value) in _logicalMap.NpcChanges)
            {
                if (npcNum >= game.Npcs.Count || game.Npcs[npcNum] == null)
                    continue;
                if (type == IconChangeType.NpcMovement)
                    game.Npcs[npcNum].MovementType = (NpcMovement)value;
                else if (type == IconChangeType.NpcSprite)
                    game.Npcs[npcNum].SpriteOrGroup = new AssetId(AssetType.ObjectGroup, value);
            }
        }

        for (int i = 0; i < _logicalMap.Npcs.Count; i++)
        {
            BuildNpc(_logicalMap.Npcs[i], i, properties, game);
            NpcManager2D.SetLinks(_logicalMap.Npcs[i], game.Npcs[i], _logicalMap.Events);
        }

        game.MapIdForNpcs = MapId;

        for (int y = 0; y < _logicalMap.Height; y++)
            for (int x = 0; x < _logicalMap.Width; x++)
                BuildThings(x, y);

        // Whatever an event puts there or takes away can be seen at once
        _logicalMap.Dirty += (_, e) =>
        {
            if (e.Type == IconChangeType.Wall)
                BuildThings(e.X, e.Y);
        };
    }

    void BuildSky()
    {
        if (_labyrinthData == null || _labyrinthData.BackgroundId.IsNone)
            return;

        _skybox?.Dispose();
        var background = Assets.LoadTexture(_labyrinthData.BackgroundId);
        if (background == null)
            Error($"Could not load background image {_labyrinthData.BackgroundId}");

        _skybox = Resolve<ICoreFactory>().CreateSkybox(background, _camera);
        if (_skybox == null)
            return;

        _skybox.Placement = new SkyPlacement(
            _labyrinthData.BackgroundTileAmount,
            _labyrinthData.BackgroundYPosition,
            DungeonCamera.FocalHeight,
            MathF.Atan(DungeonCamera.ViewWidth / 2f / DungeonCamera.FocalWidth), // The left edge of the view looks at the start
            (byte)_labyrinthData.BackgroundColour);

        if (_background != null)
            _skybox.IsVisible = _background.IsSubscribed;
    }

    // Walls and things share one number per field, so a wall can take the place of things as well
    void BuildThings(int x, int y)
    {
        if (_things.Remove((x, y), out var old))
            foreach (var thing in old)
                _sceneObjects.Remove(thing);

        if (_logicalMap.GetObject(x, y) is not { } group)
            return;

        var things = group.SubObjects
            .Select(subObject => MapObject.Build(x + 0.5f, y + 0.5f, _labyrinthData, subObject, _tilemapProperties))
            .Where(thing => thing != null)
            .ToList();

        foreach (var thing in things)
        {
            thing.IsHighlighted = _usableFields.Contains(x, y);
            _sceneObjects.Add(thing);
        }

        _things[(x, y)] = things;
    }

    // Also whoever joins on this map, as Rainer does in Jirinaar. Everybody asks the leader where the party is, and somebody without an answer ended the program
    void TellWhereTheyAre()
    {
        foreach (var player in Resolve<IGameState>().Party?.StatusBarOrder ?? [])
            player.SetPositionFunc(() => _camera.Position / TileSize);
    }

    protected override void Subscribed()
    {
        var state = Resolve<IGameState>();
        if (state.Party == null)
            return;

        TellWhereTheyAre();

        if (_labyrinthData == null)
            Setup(state);

        _background = new Background(_backgroundRed, _backgroundGreen, _backgroundBlue, () => _skybox);
        _sceneObjects.Add(_background);
        var scene = Resolve<ISceneManager>().ActiveScene;
        scene.Add(_sceneObjects);
    }

    // The map stays active when another screen is shown, the things in its scene do not. All other screens want a black background
    sealed class Background(float red, float green, float blue, Func<ISkybox> sky) : Component
    {
        protected override void Subscribed()
        {
            Raise(new SetClearColourEvent(red, green, blue, 1.0f));
            Show(true);
        }

        protected override void Unsubscribed() => Show(false);

        void Show(bool isVisible)
        {
            if (sky() is { } current)
                current.IsVisible = isVisible;
        }
    }

    protected override void Unsubscribed()
    {
        if (_sceneObjects.Parent is IScene scene)
            scene.Remove(_sceneObjects);

        _skybox?.Dispose();
        _skybox = null;
        base.Unsubscribed();
    }

    void BuildNpc(MapNpc npc, int index, TilemapRequest properties, IGameState game)
    {
        var state = game.Npcs[index];
        if (state == null)
        {
            state = new UAlbion.Formats.Assets.Save.NpcState();
            game.Npcs[index] = state;
        }

        // Saved NpcState sprites come through the save serdes typed as NpcLargeGfx (SavedGame.cs
        // hardcodes MapType.TwoD); on a 3D map they must be ObjectGroup. The stored value is a
        // raw, type-agnostic index (all these gfx types are identity-mapped), so re-key to
        // ObjectGroup preserving the id — the 3D counterpart of NpcManager2D's small/large re-key.
        if (state.SpriteOrGroup.Type is AssetType.NpcLargeGfx or AssetType.NpcSmallGfx)
            state.SpriteOrGroup = new AssetId(AssetType.ObjectGroup, state.SpriteOrGroup.Id);

        // The GROUP comes from the live NpcState (so change_npc_sprite morphs apply);
        // freshly initialised states carry the MapNpc's group.
        var group = state.SpriteOrGroup.IsNone ? npc.SpriteOrGroup : state.SpriteOrGroup;
        if (group.IsNone)
            return;

        if (group.Type != AssetType.ObjectGroup)
        {
            Warn($"[3DMap] Tried to load npc with object group of incorrect type: {group}");
            return;
        }

        // ObjectGroup references are 1-based on disk (0 = "no NPC"; 1..N selects ObjectGroups[0..N-1]).
        // LogicalMap3D.GetObject uses the same convention for tile contents.
        if (group.Id <= 0 || group.Id > _labyrinthData.ObjectGroups.Count)
        {
            Warn($"[3DMap] Tried to load object group {group.Id}, valid range 1..{_labyrinthData.ObjectGroups.Count}.");
            return;
        }

        var objectData = _labyrinthData.ObjectGroups[group.Id - 1];
        var view = new Npc3D.LogicalMap3DView(_logicalMap.Width, _logicalMap.Height, _labyrinthData.EffectiveWallWidth, _automap.BlocksSight, () => objectData);
        var npc3d = new Npc3D(state, npc, properties, view, (byte)index);
        npc3d.InitialisePosition(!game.IsNpcDisabled(MapId, (byte)index));
        foreach (var subObject in objectData.SubObjects)
        {
            var obj = MapObject.Build(state.X + 0.5f, state.Y + 0.5f, _labyrinthData, subObject, properties);
            npc3d.AddPart(obj, state.X, state.Y);
        }

        _npc3ds[index] = npc3d;
        _sceneObjects.Add(npc3d);
    }

    /// <summary>
    /// Live NPC morphs on 3D maps (the 2D counterpart lives in NpcManager2D/Npc2D):
    /// movement changes apply via NpcState (Npc3D reads MovementType per update);
    /// sprite (object-group) changes rebuild the NPC's parts. Both are recorded in the
    /// map-change collection so they replay on map re-entry.
    /// </summary>
    void OnChangeNpcMovement(ChangeNpcMovementEvent e)
    {
        var game = Resolve<IGameState>();
        if (e.NpcNum >= game.Npcs.Count || game.Npcs[e.NpcNum] == null)
            return;
        game.Npcs[e.NpcNum].MovementType = e.Mode;
        RecordNpcChange(e.NpcNum, IconChangeType.NpcMovement, (ushort)e.Mode, e.Scope);
    }

    void OnChangeNpcSprite(ChangeNpcSpriteEvent e)
    {
        var game = Resolve<IGameState>();
        if (e.NpcNum >= game.Npcs.Count || game.Npcs[e.NpcNum] == null)
            return;
        if (e.SpriteOrGroup.Type != AssetType.ObjectGroup)
        {
            Warn($"[3DMap] change_npc_sprite with non-ObjectGroup id {e.SpriteOrGroup} on a 3D map");
            return;
        }

        game.Npcs[e.NpcNum].SpriteOrGroup = e.SpriteOrGroup;
        RecordNpcChange(e.NpcNum, IconChangeType.NpcSprite, (ushort)e.SpriteOrGroup.Id, e.Scope);

        // Rebuild the NPC's visual parts from the new group.
        if (_npc3ds.TryGetValue(e.NpcNum, out var old) && old != null)
        {
            _sceneObjects.Remove(old);
            _npc3ds.Remove(e.NpcNum);
        }

        if (_tilemapProperties != null && e.NpcNum < _logicalMap.Npcs.Count)
            BuildNpc(_logicalMap.Npcs[e.NpcNum], e.NpcNum, _tilemapProperties, game);
    }

    void RecordNpcChange(byte npcNum, IconChangeType type, ushort value, EventScope scope)
    {
        bool temp = scope is EventScope.AbsTemp or EventScope.RelTemp;
        _logicalMap.Modify(npcNum, 0, type, temp, ChangeIconLayers.None, value);
    }

    async AlbionTask TileTriggered(TriggerMapTileEvent e)
    {
        // Raised by SelectionHandler3D's context menu (Examine / Manipulate / Take / TalkTo / UseItem)
        var zone = _logicalMap?.GetOffsetZone(e.X, e.Y);
        if (zone?.Node == null)
            return;

        AssetId? usedItem = null;
        if (e.Type == TriggerType.UseItem)
        {
            if (await TriggerPersonEvent.AskForItem(Exchange) is not { } item)
                return;

            usedItem = item;
        }

        var source = new EventSource(_mapData.Id, e.Type, zone.X, zone.Y);
        await RaiseA(new TriggerChainEvent(_mapData, zone.EventIndex, source) { UsedItem = usedItem }); // The clock stands still until it's over
    }

    // One after the other, until one of them leads away
    async AlbionTask FireEventChains(TriggerType type, bool log)
    {
        var zones = ZoneListPool.Shared.Borrow();
        _mapData.GetZonesOfType(zones, type.ToBitField());

        try
        {
            foreach (var zone in zones)
            {
                if (!IsSubscribed)
                    break;

                // 0xFFFF = "no chain" sentinel: legitimate for zones whose trigger mask was
                // set by a change_icon Trigger without an event chain (e.g. a Kenget6 lever
                // recording a change onto Kenget7, replayed on entry). Skip, don't throw.
                if (zone.EventIndex == EventNode.UnusedEventId)
                    continue;

                var e = new TriggerChainEvent(_mapData, zone.EventIndex, new EventSource(_mapData.Id, type, zone.X, zone.Y));
                await (log ? RaiseA(e) : RaiseQuietly(e));
            }
        }
        finally
        {
            ZoneListPool.Shared.Return(zones);
        }
    }
}