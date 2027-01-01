using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;

namespace UAlbion.Game;

public class MapManager : GameServiceComponent<IMapManager>, IMapManager
{
    public IMap Current { get; private set; }

    public MapManager()
    {

        On<DumpMapZonesEvent>(_ => OnDumpMapZones());
        OnAsync<TeleportEvent>(Teleport);
        OnAsync<LoadMapEvent>(async e =>
        {
            if (!Resolve<IGameState>().Loaded)
            {
                await RaiseA(new NewGameEvent(e.MapId, 32, 32));
                return;
            }

            await LoadMap(e.MapId, e.IsSavedGame);
            Raise(new CameraJumpEvent(0, 0));
        });
    }

    [Event("dump_map_zones", "Diagnostic: log every event zone on the current map")]
    public class DumpMapZonesEvent : Event { }

    void OnDumpMapZones()
    {
        if (Current?.MapData is not BaseMapData mapData)
        {
            Warn("[DumpMapZones] no map loaded");
            return;
        }

        for (int i = 0; i < mapData.Width * mapData.Height; i++)
        {
            var zone = mapData.GetZone(i);
            if (zone == null)
                continue;
            Info($"[Zone] ({zone.X},{zone.Y}) {zone.Trigger} chain={zone.Chain} node={zone.Node?.Id}: {zone.Node?.Event}");
        }
    }

    async AlbionTask LoadMap(MapId mapId, bool isSavedGame)
    {
        await RaiseA(new UnloadMapEvent());
        if (mapId == MapId.None) // 0 = Build a blank scene for testing / debugging
        {
            await RaiseA(new SetSceneEvent(SceneId.World2D));
            return;
        }

        // Remove old map
        bool hadMap = Current != null;
        RemoveAllChildren();
        Current = null;
        if (hadMap)
            Raise(new GarbageCollectionEvent()); // Its pictures take hundreds of MB with HD. Nobody notices the moment here, and otherwise they would only be given back long after the next maps have come

        var map = BuildMap(mapId);
        Current = map;

        if (map == null) 
            return;

        // Set the scene first to ensure scene-local components from other scenes are disabled.
        await RaiseA(new SetSceneEvent(map is Entities.Map3D.DungeonMap ? SceneId.World3D : SceneId.World2D));
        AttachChild(map);

        // The same music as before simply goes on. Events of the map may change it, and a saved game knows better.
        Raise(new Audio.SetMapMusicEvent(map.MapData.SongId.Id));

        Info($"Loaded map {mapId.Id}: {mapId}");
        await RaiseA(new MapInitEvent { IsSavedGame = isSavedGame });

        if (!isSavedGame)
            Raise(new Audio.PlayMapMusicEvent());
    }

    IMap BuildMap(MapId mapId)
    {
        var mapData = Assets.LoadMap(mapId);
        if (mapData == null)
            return null;

        if (mapData is BaseMapData map)
            TryResolve<IPictureStore>()?.Fetch(map);
        var scene3d = Resolve<ISceneManager>().GetScene(SceneId.World3D);

        return mapData switch
        {
            MapData2D map2d => new Entities.Map2D.FlatMap(mapId, map2d),
            MapData3D map3d => new Entities.Map3D.DungeonMap(mapId, map3d, scene3d.Camera),
            _ => null
        };
    }

    async AlbionTask Teleport(TeleportEvent e)
    {
        if (e.ExitType == MapExitType.EndSequence) // The last event of the game
        {
            await RaiseA(new PlayFilmEvent(Base.Video.Credits)); // The original leaves this to the menu
            Raise(new StoryEndedEvent());
            Raise(new PushSceneEvent(SceneId.MainMenu));
            return;
        }

        var (mapId, x, y, direction) = GetGoal(e, Current);
        bool isMoving = mapId != Current?.MapId || (x, y) != Current.PartyPosition;

        // Raise event rather than calling directly so that GameState.Map will get updated.
        // Need to explicitly pass null sender as this class handles the event.
        if (mapId != Current?.MapId)
        {
            await Exchange.RaiseA(new LoadMapEvent(mapId), null);
            if (mapId != Current?.MapId) // The first event of the map has already led somewhere else
                return;
        }

        Raise(new PartyJumpEvent(x, y));

        if (direction != Direction.Unchanged)
            Raise(new PartyTurnEvent(direction));

        Raise(new CameraJumpEvent(x, y));

        // Something may be waiting there. Much of the story begins this way.
        if (isMoving) // Otherwise a chain that leads to its own square would never end
            await RaiseA(new PlayerEnteredTileEvent(x, y));
    }

    /// <summary>
    /// Where a teleport leads. What it leaves open comes from the party: the square it has entered (not the one where the
    /// event is, a door is opened from outside) and the direction in which it looks.
    /// </summary>
    public static (MapId MapId, int X, int Y, Direction Direction) GetGoal(TeleportEvent e, IMap current)
    {
        var (x, y) = current?.PartyPosition ?? (0, 0);
        var mapId = e.MapId.IsNone ? current?.MapId ?? MapId.None : e.MapId;
        return (
            mapId,
            e.ExitType is MapExitType.RelativeX or MapExitType.RelativeXY ? x + (sbyte)e.X : e.X == 0 ? x : e.X,
            e.ExitType is MapExitType.RelativeY or MapExitType.RelativeXY ? y + (sbyte)e.Y : e.Y == 0 ? y : e.Y,
            e.Direction == Direction.Unchanged && current != null ? current.PartyDirection : e.Direction);
    }
}
