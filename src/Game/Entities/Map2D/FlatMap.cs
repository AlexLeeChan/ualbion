using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map2D;

public class FlatMap : GameComponent, IMap
{
    readonly MapData2D _mapData;
    readonly Container _sceneObjects;
    LogicalMap2D _logicalMap;
    PartyCaterpillar _partyMovement;
    NpcManager2D _people;
    readonly List<IComponent> _players = [];
    bool _partyHidden; // By a script. Lasts until the party is shown again or enters another map

    public MapId MapId { get; }
    public MapType MapType => _logicalMap.UseSmallSprites ? MapType.TwoDOutdoors : MapType.TwoD;
    public Vector3 TileSize => new(16, 16, 1);
    public Direction PartyDirection => _partyMovement?.FacingDirection ?? Direction.North;
    public (int X, int Y) PartyPosition => _partyMovement?.Position ?? (0, 0);
    public IMapData MapData => _mapData;
    public bool IsPartyWatched => _people?.IsPartyWatched == true;
    public float BaseCameraHeight => 0.0f;
    public override string ToString() => $"FlatMap: {MapId} ({MapId.Id})";

    MapRenderable2D _renderable;

    public FlatMap(MapId mapId, MapData2D mapData)
    {
        MapId = mapId;
        _mapData = mapData ?? throw new ArgumentNullException(nameof(mapData));
        _sceneObjects = new($"MapObjects_{mapId}");

        OnAsync<PlayerEnteredTileEvent>(OnPlayerEnteredTile);
        On<NpcEnteredTileEvent>(OnNpcEnteredTile);
        On<ChangeIconEvent>(ChangeIcon);
        OnAsync<MapInitEvent>(e => e.IsSavedGame ? AlbionTask.CompletedTask : FireEventChains(TriggerType.MapInit, true));
        OnAsync<StepElapsedEvent>(_ => OnStep());
        OnAsync<HourElapsedEvent>(_ => FireEventChains(TriggerType.EveryHour, true));
        OnAsync<DayElapsedEvent>(_ => FireEventChains(TriggerType.EveryDay, true));
        On<PartyChangedEvent>(_ => RebuildPartyMembers());
        After<SetPartyLeaderEvent>(_ => RebuildPartyMembers());
        On<PicturesInUseEvent>(e =>
        {
            e.Ids.Add((AssetId)_mapData.TilesetId.ToTilesetGfx());
            foreach (var npc in _mapData.Npcs)
                if (npc is { SpriteOrGroup.IsNone: false })
                    e.Ids.Add(npc.SpriteOrGroup);
            if (e.IsAnnounced) MapPictures.AddFights(e, _mapData, Assets);
        });
        On<PicturesChangedEvent>(_ => _renderable?.SetTileset(Assets.LoadTileGraphics(_mapData.TilesetId.ToTilesetGfx())));
        On<PartyOffEvent>(_ => ShowParty(false));
        On<PartyOnEvent>(_ => ShowParty(true));
        OnAsync<TriggerMapTileEvent>(TileTriggered);
        // On<UnloadMapEvent>(_ => Unload());
    }

    void Setup()
    {
        var tileSize = new Vector2(TileSize.X, TileSize.Y);
        var state = Resolve<IGameState>();
        var gameFactory = Resolve<IGameFactory>();

        _logicalMap = AttachChild(new LogicalMap2D(Assets, _mapData, state.TemporaryMapChanges, state.PermanentMapChanges) { TileSize = tileSize });

        AttachChild(new ScriptManager());
        var tileset = Assets.LoadTileGraphics(_logicalMap.TileData.Id.ToTilesetGfx());
        // Where somebody can stand in front of a thing depends on its lowest corner: always that of the original
        var mods = TryResolve<IModApplier>();
        var original = mods?.HasHd == true ? (ITileGraphics)mods.LoadOriginal(_logicalMap.TileData.Id.ToTilesetGfx()) : tileset;
        var ground = AttachChild(new Ground2D(_logicalMap, original, (x, y, except) => _people?.IsSomebodyAt(x, y, except) == true));
        AttachChild(new Collider2D(ground));

        // The renderable and selector are children of the Scene, so we don't render the map when the player is in the main menu / inventory screen / combat
        var renderable = _renderable = new MapRenderable2D(
            _logicalMap,
            tileset,
            gameFactory,
            tileSize);

        var selector = new SelectionHandler2D(_logicalMap, renderable, () => _people);
        selector.HighlightIndexChanged += (_, x) => renderable.SetHighlightIndex(x);

        _sceneObjects.Add(renderable);
        _sceneObjects.Add(selector);

        var movementSettings = _logicalMap.UseSmallSprites
            ? new MovementSettings(SmallSpriteAnimations.Frames)
            {
                MaxTrailDistance = ReadVar(V.Game.PartyMovement.MaxTrailDistanceSmall),
                MinTrailDistance = ReadVar(V.Game.PartyMovement.MinTrailDistanceSmall),
                TicksPerFrame = ReadVar(V.Game.PartyMovement.TicksPerFrame),
                TicksPerTile = 2 * ReadVar(V.Game.PartyMovement.TicksPerTile) // Half as many pixels per picture as with large figures (Init_2D_party_path)
            }
            : new MovementSettings(LargeSpriteAnimations.Frames)
            {
                MaxTrailDistance = ReadVar(V.Game.PartyMovement.MaxTrailDistanceLarge),
                MinTrailDistance = ReadVar(V.Game.PartyMovement.MinTrailDistanceLarge),
                TicksPerFrame = ReadVar(V.Game.PartyMovement.TicksPerFrame),
                TicksPerTile = ReadVar(V.Game.PartyMovement.TicksPerTile)
            };

        var initialPos = new Vector2(_logicalMap.Width / 2.0f, _logicalMap.Height / 2.0f);
        _partyMovement = AttachChild(new PartyCaterpillar(initialPos, Direction.East, movementSettings));
        Raise(new CameraJumpEvent((int)initialPos.X, (int)initialPos.Y));

        _people = AttachChild(new NpcManager2D(_logicalMap, _sceneObjects));
        RebuildPartyMembers();
    }

    protected override void Subscribed()
    {
        Raise(new SetClearColourEvent(0,0,0, 1.0f));
        if (_logicalMap == null)
            Setup();

        var scene = Resolve<ISceneManager>().ActiveScene;
        scene.Add(_sceneObjects);
    }

    protected override void Unsubscribed()
    {
        if (_sceneObjects.Parent is IScene scene)
            scene.Remove(_sceneObjects);

        base.Unsubscribed();
    }

    void ShowParty(bool show)
    {
        _partyHidden = !show;
        RebuildPartyMembers();
    }

    void RebuildPartyMembers()
    {
        if (_logicalMap == null)
            return;

        foreach (var player in _players)
            player.Remove();
        _players.Clear();

        var state = Resolve<IGameState>();

        if (state.Party == null)
            return;

        int i = 0;
        foreach (var player in state.Party.WalkOrder) // The leader goes first
        {
            var iCopy = i; // Make a copy to ensure each closure captures its own number.
            player.SetPositionFunc(() => _partyMovement.GetPositionHistory(iCopy).Item1);
            (Vector3, int) PositionFunc() => _partyMovement.GetPositionHistory(iCopy);

            // The unconscious are carried along unseen. Whoever leads goes on ahead all the same, as long as he has any life left
            var combat = state.GetSheet(player.Id.ToSheet())?.Combat;
            if ((combat?.Conditions & PlayerConditions.Unconscious) != 0 && (player != state.Party.Leader || combat?.LifePoints.Current == 0))
                continue;

            i++;
            if (_partyHidden)
                continue;

            IComponent sprite = _logicalMap.UseSmallSprites
                ? new SmallPlayer(player.Id, PositionFunc, TileSize)
                : new LargePlayer(player.Id, PositionFunc, TileSize);

            _players.Add(sprite);
            _sceneObjects.Add(sprite);
        }
    }

    // ReSharper disable once UnusedParameter.Local
    // With every step of 75 seconds everything happens again that happens to somebody who enters the square of the party (Next_step).
    // The data counts on it: what is meant to happen once is switched off by the chain itself.
    async AlbionTask OnStep()
    {
        if (_logicalMap == null || Resolve<IEventManager>().Contexts.Count > 0)
            return;

        await FireEventChains(TriggerType.EveryStep, false);
        if (IsSubscribed && _partyMovement != null && Resolve<IEventManager>().Contexts.Count == 0) // Otherwise the party has left
            await TriggerSquares(PartyPosition.X, PartyPosition.Y);
    }

    // One after the other, until one of them leads away
    async AlbionTask FireEventChains(TriggerType type, bool log)
    {
        var zones = ZoneListPool.Shared.Borrow();
        _logicalMap.GetZonesOfType(zones, type.ToBitField());

        try
        {
            foreach (var zone in zones)
            {
                if (!IsSubscribed)
                    break;

                // 0xFFFF = "no chain" sentinel: legitimate for zones whose trigger mask was
                // set by a change_icon Trigger without an event chain (e.g. cross-map lever
                // effects replayed on entry). The tile-entry paths skip these via the
                // zone.Node null-check; the bulk path must skip them too, not throw.
                if (zone.EventIndex == EventNode.UnusedEventId)
                    continue;

                var e = new TriggerChainEvent(_logicalMap.EventSet, zone.EventIndex, new EventSource(_mapData.Id, type, zone.X, zone.Y));
                await (log ? RaiseA(e) : RaiseQuietly(e));
            }
        }
        finally
        {
            ZoneListPool.Shared.Return(zones);
        }
    }

    void OnNpcEnteredTile(NpcEnteredTileEvent e)
    {
        if (_people?.GetEventAt(e.X, e.Y, TriggerType.Npc) is { } somebody) // People come before the square here as well
        {
            Raise(new TriggerChainEvent(somebody.EventSet, somebody.EntryPoint, new EventSource(_mapData.Id, TriggerType.Npc, e.X, e.Y) { NpcNumber = e.NpcNum }));
            return;
        }

        var zone = _logicalMap.GetOffsetZone(e.X, e.Y);
        if (zone?.Node == null)
            return;

        if ((zone.Trigger & TriggerTypes.Npc) == 0)
            return;

        var source = new EventSource(_mapData.Id, TriggerType.Npc, zone.X, zone.Y) { NpcNumber = e.NpcNum };
        Raise(new TriggerChainEvent(_logicalMap.EventSet, zone.EventIndex, source));
    }

    AlbionTask OnPlayerEnteredTile(PlayerEnteredTileEvent e) => TriggerSquares(e.X, e.Y);

    /// <summary>What happens where the party stands. Large figures stand on two squares</summary>
    async AlbionTask TriggerSquares(int x, int y)
    {
        await TriggerSquare(x, y);
        if (_logicalMap.UseSmallSprites || !IsSubscribed || PartyPosition != (x, y) || !IsLeaderAwake())
            return;

        await TriggerSquare(x + 1, y);
    }

    bool IsLeaderAwake() => PlayerConditionMasks.CanAct(TryResolve<IParty>()?.Leader?.Effective);

    AlbionTask TriggerSquare(int x, int y)
    {
        if (_people?.GetEventAt(x, y, TriggerType.Normal) is { } somebody) // People come before the square
            return RaiseA(somebody);

        var zone = _logicalMap.GetOffsetZone(x, y);
        if (zone?.Node == null)
            return AlbionTask.CompletedTask;

        if ((zone.Trigger & TriggerTypes.Normal) == 0)
            return AlbionTask.CompletedTask;

        var source = new EventSource(_mapData.Id, TriggerType.Normal, zone.X, zone.Y);
        return RaiseA(new TriggerChainEvent(_mapData, zone.EventIndex, source));
    }

    async AlbionTask TileTriggered(TriggerMapTileEvent e)
    {
        var zone = _logicalMap.GetOffsetZone(e.X, e.Y);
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
        await RaiseA(new TriggerChainEvent(_logicalMap.EventSet, zone.EventIndex, source) { UsedItem = usedItem }); // The clock stands still until it's over
    }

    void ChangeIcon(ChangeIconEvent e)
    {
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
}
