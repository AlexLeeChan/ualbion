using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map3D;

public class MapRenderable3D : GameComponent
{
    readonly LogicalMap3D _logicalMap;
    readonly LabyrinthData _labyrinthData;
    readonly TilemapRequest _properties;
    // readonly IDictionary<int, IList<int>> _tilesByDistance = new Dictionary<int, IList<int>>();
    readonly HashSet<int> _dirty = [];
    IExtrudedTilemap _tilemap;
    // bool _isSorting;
    bool _fullUpdate = true;
    int _frameCount;
    float _shadeFactor = -1; // Current state of the eyes
    int _extraLight;

    /// <summary>
    /// Everything fades with the distance, in dungeons to black and in the open to grey (Update_shade_factor). How quickly depends on the
    /// light. The eyes get used to a new light within a moment.
    /// </summary>
    void UpdateLight(float seconds)
    {
        if (Camera is not { } camera)
            return;

        const float changePerSecond = 20 * 20;
        var mapData = _logicalMap.Events as UAlbion.Formats.Assets.IMapData;
        float target = Magic.DungeonLighting.ShadeFactor(_labyrinthData.FogDistance, TryResolve<IGameState>(), TryResolve<IParty>(), mapData, Assets, _extraLight);
        _shadeFactor = _shadeFactor < 0
            ? target
            : _shadeFactor + Math.Clamp(target - _shadeFactor, -changePerSecond * seconds, changePerSecond * seconds);

        if (camera.Shading?.Factor == _shadeFactor / 1024)
            return;

        // Each side of the walls has its own brightness
        float wall(int level) => level * _labyrinthData.Lighting / 100;
        camera.Shading = new DepthShading(
            _shadeFactor / 1024,
            _labyrinthData.FogMode,
            _labyrinthData.MaxLight,
            new Vector3(_labyrinthData.FogRed, _labyrinthData.FogGreen, _labyrinthData.FogBlue) / 255,
            FirstLuminousIndex,
            new Vector4(wall(-20), wall(-1), wall(-18), 0));
    }

    PerspectiveCamera Camera => TryResolve<ICameraProvider>()?.Camera as PerspectiveCamera;

    // In buildings and caves the last colours of the palette are lamps and the like, in the open they aren't
    int FirstLuminousIndex => ((_logicalMap.Events as UAlbion.Formats.Assets.IMapData)?.RestMode ?? RestMode.NoResting) is RestMode.Wait or RestMode.RestUntilDawn ? 256 : 192;

    Vector4 _lastFog = new(-1, -1, -1, -1);
    /// <summary>
    /// #39 (opt-in, default off): set the distance-fog parameters for the dungeon shader. When
    /// Game.Graphics.DungeonFog is on, distant geometry fades toward the map's fog/background colour
    /// across [far*0.35, far*0.9] (camera-relative, so it scales to any map). Off = vanilla full-bright.
    /// </summary>
    void RecomputeFog()
    {
        if (_tilemap == null)
            return;

        Vector4 fog;
        if (!ReadVar(V.Game.Graphics.DungeonFog))
        {
            fog = System.Numerics.Vector4.Zero; // z = enable = 0
        }
        else
        {
            // Distances are in the extruded-tilemap's view-space units, which are normalised to ~1 per
            // tile (NOT the 512-unit map space, and unrelated to the ~256k camera far plane - both were
            // empirically ruled out via a depth-visualisation pass). Ramp from ~2.5 to ~8 tiles ahead;
            // strength capped at 0.8 so the farthest visible geometry keeps some of its own colour.
            fog = new Vector4(2.5f, 8f, 1f, 0.8f);
        }

        if (fog != _lastFog)
        {
            _tilemap.Fog = fog;
            _lastFog = fog;
        }

        // #33: synthetic bump/relief strength (0 = off). Opt-in, default vanilla.
        float bump = ReadVar(V.Game.Graphics.BumpMapping) ? 1.0f : 0.0f;
        if (System.Math.Abs(_lastBump - bump) > 1e-4f)
        {
            _tilemap.Shade = new Vector4(bump, 0, 0, 0);
            _lastBump = bump;
        }
    }
    float _lastBump = -1f;

    public MapRenderable3D(LogicalMap3D logicalMap, LabyrinthData labyrinthData, TilemapRequest properties)
    {
        ArgumentNullException.ThrowIfNull(logicalMap);
        ArgumentNullException.ThrowIfNull(labyrinthData);

        On<PrepareFrameEvent>(_ => Update());
        On<EngineUpdateEvent>(e => UpdateLight(e.DeltaSeconds));
        On<AmbientLightEvent>(e => _extraLight += e.Delta); // For testing
        // On<SortMapTilesEvent>(e => _isSorting = e.IsSorting);
        _logicalMap = logicalMap;
        _labyrinthData = labyrinthData;
        _properties = properties;

        _logicalMap.Dirty += (_, args) =>
        {
            if (args.Type is IconChangeType.Floor or IconChangeType.Ceiling or IconChangeType.Wall)
                _dirty.Add(_logicalMap.Index(args.X, args.Y));
        };
    }

    protected override void Subscribed()
    {
        Raise(new LoadPaletteEvent(_logicalMap.PaletteId));

        if (_tilemap != null)
            return;

        _properties.TileCount = _logicalMap.Width * _logicalMap.Height;
        _properties.DayPalette = Assets.LoadPalette(_logicalMap.PaletteId);

        if (NightPalettes.TryGetValue(_logicalMap.PaletteId, out var nightPaletteId))
            _properties.NightPalette = Assets.LoadPalette(nightPaletteId);

        if (TryResolve<IEtmManager>() is not { } etmManager)
            return; // Without a window there is nothing to draw

        _tilemap = etmManager.CreateTilemap(_properties);

        for (int i = 0; i < _labyrinthData.FloorAndCeilings.Count; i++)
        {
            var floorInfo = _labyrinthData.FloorAndCeilings[i];
            _tilemap.DefineFloor(i + 1, Assets.LoadTexture(floorInfo?.SpriteId ?? AssetId.None));
        }

        for (int i = 0; i < _labyrinthData.Walls.Count; i++)
        {
            var wallInfo = _labyrinthData.Walls[i];
            if (wallInfo == null)
                continue;

            ITexture wall = Assets.LoadTexture(wallInfo.SpriteId);
            if (wall == null)
                continue;

            bool isAlphaTested = (wallInfo.Properties & Wall.WallFlags.AlphaTested) != 0;
            // Entry 0 is a hole. In some walls it is filled with a half transparent colour (force fields and the like)
            byte? tint = (wallInfo.Properties & Wall.WallFlags.Transparent) != 0 ? wallInfo.TransparentColour : null;
            _tilemap.DefineWall(i + 1, wall, 0, 0, 0, isAlphaTested, tint);

            foreach(var overlayInfo in wallInfo.Overlays)
            {
                if (overlayInfo.SpriteId.IsNone)
                    continue;

                var overlay = Assets.LoadTexture(overlayInfo.SpriteId);
                _tilemap.DefineWall(i + 1, overlay, overlayInfo.XOffset, overlayInfo.YOffset, overlayInfo.IsMasked ? 0 : null, isAlphaTested, tint);
            }
        }

        _tilemap.FirstLuminousIndex = FirstLuminousIndex;
        _tilemap.HasBackSides = true;
        _tilemap.AmbientLightLevel = 0; // The light depends on the distance, see UpdateLight
        _fullUpdate = true;
    }

    protected override void Unsubscribed()
    {
        if (Camera is { } camera)
            camera.Shading = null;

        _tilemap?.Dispose();
        _tilemap = null;
    }

    void SetTile(int index, int order, int frameCount)
    {
        var (floorIndex, floor) = _logicalMap.GetFloor(index);
        var (ceilingIndex, ceiling) = _logicalMap.GetCeiling(index);
        var (wallIndex, wall) = _logicalMap.GetWall(index);

        EtmTileFlags flags = 0;
        if (floor != null)
        {
            if ((floor.Properties & FloorAndCeiling.FcFlags.Bouncy) != 0)
                flags |= EtmTileFlags.FloorBackAndForth;

            if ((floor.Properties & FloorAndCeiling.FcFlags.SelfIlluminating) != 0)
                flags |= EtmTileFlags.FloorUnshaded;
        }

        if (ceiling != null)
        {
            if ((ceiling.Properties & FloorAndCeiling.FcFlags.Bouncy) != 0)
                flags |= EtmTileFlags.CeilingBackAndForth;

            if ((ceiling.Properties & FloorAndCeiling.FcFlags.SelfIlluminating) != 0)
                flags |= EtmTileFlags.CeilingUnshaded;
        }

        if (wall != null)
        {
            if ((wall.Properties & Wall.WallFlags.Bouncy) != 0)
                flags |= EtmTileFlags.WallBackAndForth;

            if ((wall.Properties & (Wall.WallFlags.AlphaTested | Wall.WallFlags.Transparent)) != 0)
                flags |= EtmTileFlags.Translucent;

            if ((wall.Properties & Wall.WallFlags.SelfIlluminating) != 0)
                flags |= EtmTileFlags.WallUnshaded;
        }

        // #65 (opt-in, default off): brighten tiles the party can interact with (zones carrying an
        // action trigger), using the existing Highlight shader path.
        if (ReadVar(V.Game.Graphics.HighlightInteractableTiles))
        {
            const UAlbion.Formats.Assets.Maps.TriggerTypes actionMask =
                UAlbion.Formats.Assets.Maps.TriggerTypes.Examine | UAlbion.Formats.Assets.Maps.TriggerTypes.Manipulate |
                UAlbion.Formats.Assets.Maps.TriggerTypes.Take | UAlbion.Formats.Assets.Maps.TriggerTypes.TalkTo |
                UAlbion.Formats.Assets.Maps.TriggerTypes.UseItem;
            var zone = _logicalMap.GetZone(index);
            if (zone?.Node != null && (zone.Trigger & actionMask) != 0)
                flags |= EtmTileFlags.Highlight;
        }

        _tilemap.SetTile(order, floorIndex, ceilingIndex, wallIndex, frameCount, flags);
    }

    void Update()
    {
        if (_tilemap == null)
            return;

        RecomputeFog(); // #39: cheap; only writes the uniform when the fog params actually change

        var frameCount =  (Resolve<IGameState>()?.TickCount ?? 0) / ReadVar(V.Game.Time.FastTicksPerMapTileFrame);

        if (_frameCount != frameCount)
        {
            _dirty.UnionWith(_tilemap.AnimatedTiles);
            _frameCount = frameCount;
        }

        if (_fullUpdate)
        {
            using var _ = PerfTracker.FrameEvent("5.1 Update tilemap");
            for (int j = 0; j < _logicalMap.Height; j++)
            {
                for (int i = 0; i < _logicalMap.Width; i++)
                {
                    int index = _logicalMap.Index(i, j);
                    SetTile(index, index, _frameCount);
                }
            }

            _fullUpdate = false;
        }
        else if (_dirty.Count > 0)
        {
            foreach (var index in _dirty)
                SetTile(index, index, _frameCount);
        }
        _dirty.Clear();
    }

/*
    void SortingUpdate()
    {
        using var _ = PerfTracker.FrameEvent("5.1 Update tilemap (sorting)");

        foreach (var list in _tilesByDistance.Values)
            list.Clear();

        var camera = Resolve<ICameraProvider>().Camera;
        var cameraTilePosition = camera.Position;

        var map = Resolve<IMapManager>().Current;
        if (map != null)
            cameraTilePosition /= map.TileSize;

        int cameraTileX = (int)cameraTilePosition.X;
        int cameraTileY = (int)cameraTilePosition.Y;

        for (int j = 0; j < _logicalMap.Height; j++)
        {
            for (int i = 0; i < _logicalMap.Width; i++)
            {
                int distance = Math.Abs(j - cameraTileY) + Math.Abs(i - cameraTileX);
                if(!_tilesByDistance.TryGetValue(distance, out var list))
                {
                    list = new List<int>();
                    _tilesByDistance[distance] = list;
                }

                int index = j * _logicalMap.Width + i;
                list.Add(index);
            }
        }

        int order = 0;
        foreach (var distance in _tilesByDistance.OrderByDescending(x => x.Key).ToList())
        {
            if (distance.Value.Count == 0)
            {
                _tilesByDistance.Remove(distance.Key);
                continue;
            }

            foreach (var index in distance.Value)
            {
                SetTile(index, order, _frameCount);
                order++;
            }
        }
    }
*/
}
