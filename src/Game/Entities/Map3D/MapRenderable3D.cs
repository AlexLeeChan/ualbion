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
    readonly HashSet<int> _highlighted = [];
    IReadOnlyList<IReadOnlySet<int>> _things = []; // On each wall
    IExtrudedTilemap _tilemap;
    // bool _isSorting;
    bool _fullUpdate = true;
    int _frameCount;
    bool _isNextFrame;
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
        if (IsMistDenser)
            target *= DenserMist;

        _shadeFactor = _shadeFactor < 0
            ? target
            : _shadeFactor + Math.Clamp(target - _shadeFactor, -changePerSecond * seconds, changePerSecond * seconds);

        // As soon as it is darker than the night, the distance is black as well (Blend_map_palette)
        var colour = TryResolve<IPaletteManager>() is { Blend: > 1 }
            ? Vector3.Zero
            : new Vector3(_labyrinthData.FogRed, _labyrinthData.FogGreen, _labyrinthData.FogBlue) / 255;

        if (camera.Shading is { } old && old.Factor == _shadeFactor / 1024 && old.Colour == colour)
            return;

        // Each side of the walls has its own brightness
        float wall(int level) => level * _labyrinthData.Lighting / 100;
        camera.Shading = new DepthShading(
            _shadeFactor / 1024,
            _labyrinthData.FogMode,
            _labyrinthData.MaxLight,
            colour,
            FirstLuminousIndex,
            new Vector4(wall(-20), wall(-1), wall(-18), 0));
    }

    const float DenserMist = 2; // Everything is as pale as it would be at twice the distance
    bool IsMistDenser => !_labyrinthData.BackgroundId.IsNone && ReadVar(V.Game.Graphics.DungeonFog); // Under a roof it is the light that fades

    PerspectiveCamera Camera => TryResolve<ICameraProvider>()?.Camera as PerspectiveCamera;

    // In buildings and caves the last colours of the palette are lamps and the like, in the open they aren't
    int FirstLuminousIndex => ((_logicalMap.Events as UAlbion.Formats.Assets.IMapData)?.RestMode ?? RestMode.NoResting) is RestMode.Wait or RestMode.RestUntilDawn ? 256 : 192;

    float _lastBump = -1f;
    void UpdateRelief()
    {
        // #33: synthetic bump/relief strength (0 = off). Opt-in, default vanilla.
        float bump = ReadVar(V.Game.Graphics.BumpMapping) ? 1.0f : 0.0f;
        if (Math.Abs(_lastBump - bump) > 1e-4f)
        {
            _tilemap.Shade = new Vector4(bump, 0, 0, 0);
            _lastBump = bump;
        }
    }

    public MapRenderable3D(LogicalMap3D logicalMap, LabyrinthData labyrinthData, TilemapRequest properties)
    {
        ArgumentNullException.ThrowIfNull(logicalMap);
        ArgumentNullException.ThrowIfNull(labyrinthData);

        On<PrepareFrameEvent>(_ => Update());
        On<SlowClockEvent>(_ => _isNextFrame = true);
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

        if (_tilemap != null) // Back from another screen
        {
            Resolve<IEtmManager>().ShowTilemap(_tilemap);
            _fullUpdate = true;
            return;
        }

        Build();
    }

    /// <summary>To be called when the pictures are others now, also while another screen is there</summary>
    public void ExchangePictures()
    {
        if (_tilemap != null && IsSubscribed)
            TryResolve<IEtmManager>()?.HideTilemap(_tilemap);

        _tilemap = null;
        if (IsSubscribed)
            Build();
    }

    TilemapKey KeyOf(bool isHd) => new(_logicalMap.Id, isHd, _properties.SmoothTextures);
    bool IsHd => TryResolve<UAlbion.Formats.IModApplier>()?.IsHd == true;

    void Build()
    {
        if (TryResolve<IEtmManager>() is not { } etmManager)
            return; // Without a window there is nothing to draw

        _lastBump = -1;
        _fullUpdate = true;
        LoadPalettes();
        var store = TryResolve<IPictureStore>();
        _tilemap = store?.FindTilemap(KeyOf(IsHd));
        if (_tilemap == null)
        {
            _properties.IsHidden = false;
            _tilemap = Compose(etmManager, x => Assets.LoadTexture(x));
            store?.AddTilemap(KeyOf(IsHd), _tilemap, false);
            return;
        }

        if (_tilemap.DayWalls != null) (_tilemap.DayWalls.Palette, _tilemap.DayFloors.Palette) = (_properties.DayPalette, _properties.DayPalette);
        if (_tilemap.NightWalls != null) (_tilemap.NightWalls.Palette, _tilemap.NightFloors.Palette) = (_properties.NightPalette, _properties.NightPalette);
        etmManager.ShowTilemap(_tilemap);
    }

    void LoadPalettes()
    {
        _properties.TileCount = _logicalMap.Width * _logicalMap.Height;
        _properties.DayPalette = Assets.LoadPalette(_logicalMap.PaletteId);
        _properties.NightPalette = NightPalettes.Load(_logicalMap.PaletteId, _properties.DayPalette, Assets);
    }

    /// <summary>Puts together the walls and floors of the set that isn't shown now, beside the game, if that hasn't been done yet. All of its pictures have been read</summary>
    public void PrepareOther(IPictureStore store, UAlbion.Formats.IModApplier mods)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(mods);
        if (TryResolve<IEtmManager>() is not { } etmManager || store.HasTilemap(KeyOf(!mods.IsHd)))
            return;

        if (_properties.TileCount == 0)
            LoadPalettes();
        _properties.IsHidden = true;
        store.AddTilemap(KeyOf(!mods.IsHd), Compose(etmManager, x => mods.IsInHd(x) ? mods.GetPicture(x, !mods.IsHd)?.Asset as ITexture : Assets.LoadTexture(x)), true);
        if (_tilemap != null)
            store.AddTilemap(KeyOf(mods.IsHd), _tilemap, false); // It may have been there before the store
    }

    PictureColours Colours => ReadVar(V.User.Gameplay.HdMapColours) ? new(_properties.DayPalette, _logicalMap.Id) : PictureColours.AsTheyAre;

    IExtrudedTilemap Compose(IEtmManager etmManager, Func<AssetId, ITexture> read)
    {
        var colours = Colours;
        ITexture load(AssetId id) => colours.Of(read(id)); // By night as well: what is lighter and darker in a picture doesn't depend on the hour
        var result = etmManager.CreateTilemap(_properties);
        for (int i = 0; i < _labyrinthData.FloorAndCeilings.Count; i++)
        {
            var floorInfo = _labyrinthData.FloorAndCeilings[i];
            result.DefineFloor(i + 1, load((AssetId?)floorInfo?.SpriteId ?? AssetId.None));
        }

        _things = _logicalMap.Events is MapData3D map ? WallThings.Find(_labyrinthData, map, UsableFields.Any) : [];
        for (int i = 0; i < _labyrinthData.Walls.Count; i++)
        {
            var wallInfo = _labyrinthData.Walls[i];
            if (wallInfo == null)
                continue;

            ITexture wall = load(wallInfo.SpriteId);
            if (wall == null)
                continue;

            bool isAlphaTested = (wallInfo.Properties & Wall.WallFlags.AlphaTested) != 0;
            // Entry 0 is a hole. In some walls it is filled with a half transparent colour (force fields and the like)
            byte? tint = (wallInfo.Properties & Wall.WallFlags.Transparent) != 0 ? wallInfo.TransparentColour : null;
            result.DefineWall(i + 1, wall, 0, 0, 0, isAlphaTested, tint);

            for (int n = 0; n < wallInfo.Overlays.Count; n++)
            {
                var overlayInfo = wallInfo.Overlays[n];
                if (overlayInfo.SpriteId.IsNone)
                    continue;

                var overlay = load(overlayInfo.SpriteId);
                result.DefineWall(i + 1, overlay, overlayInfo.XOffset, overlayInfo.YOffset, overlayInfo.IsMasked ? 0 : null, isAlphaTested, tint, i < _things.Count && _things[i].Contains(n));
            }
        }

        result.FirstLuminousIndex = FirstLuminousIndex;
        result.HasBackSides = true;
        result.AmbientLightLevel = 0; // The light depends on the distance, see UpdateLight
        return result;
    }

    protected override void Unsubscribed()
    {
        if (Camera is { } camera)
            camera.Shading = null;

        // It is needed again as soon as the backpack or the like is closed. When the party has left the map, everything goes away together with it
        if (_tilemap != null)
            TryResolve<IEtmManager>()?.HideTilemap(_tilemap);
    }

    /// <summary>The thing on the wall of a field, or all of it, or the floor if there is no wall, see <see cref="UsableFields"/></summary>
    public void Highlight(int x, int y, bool isHighlighted)
    {
        int index = _logicalMap.Index(x, y);
        if (isHighlighted ? _highlighted.Add(index) : _highlighted.Remove(index))
            _dirty.Add(index);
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

        if (_highlighted.Contains(index))
            flags |= wallIndex > 0 && wallIndex <= _things.Count && _things[wallIndex - 1].Count > 0 ? EtmTileFlags.HighlightThing : EtmTileFlags.Highlight;

        _tilemap.SetTile(order, floorIndex, ceilingIndex, wallIndex, frameCount, flags);
    }

    void Update()
    {
        if (_tilemap == null)
            return;

        UpdateRelief();

        if (_isNextFrame)
        {
            _isNextFrame = false;
            _dirty.UnionWith(_tilemap.AnimatedTiles);
            _frameCount++;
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
