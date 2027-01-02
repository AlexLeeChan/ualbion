using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Entities.Map3D;

[Event("show_automap", "Open or close the map of a dungeon or 3D town")]
public class ShowAutomapEvent : Event { }

[Event("reveal_automap", "The next time the map is opened, it also shows people, monsters and traps (Map View spell)")]
public class RevealAutomapEvent : Event { }

public interface IAutomapper
{
    /// <summary>The map as the party knows it at the moment</summary>
    /// <param name="viewWidth">How much of it can be seen at once, in pixels</param>
    AutomapPicture Compose(int viewWidth = AutomapPicture.ScreenWidth);
    void Draw(AutomapPicture map, Span<uint> target, int width, int height, (int X, int Y) scroll, int time);
    PaletteId PaletteId { get; }
    (int X, int Y) PartyTile { get; }

    /// <summary>What to write when the mouse is on a symbol</summary>
    IText Describe(AutomapSymbol symbol, int x, int y);

    /// <summary>Go to one of the points the party has been to. Returns false when there is none</summary>
    bool Travel(int x, int y);
}

/// <summary>
/// Remembers which fields of a 3D map the party has seen, and knows what is to be drawn there (AUTOMAP.C).
/// </summary>
public class Automapper : GameServiceComponent<IAutomapper>, IAutomapper
{
    readonly LogicalMap3D _map;
    readonly MapData3D _mapData;
    readonly ICamera _camera;
    readonly Automap _known;
    readonly Dictionary<int, uint[]> _floors = [];
    AutomapPicture.Picture _picture;
    bool _hasLooked;
    bool _isMagic;

    public Automapper(LogicalMap3D map, MapData3D mapData, ICamera camera)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _mapData = mapData ?? throw new ArgumentNullException(nameof(mapData));
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _known = new Automap(_map.Width, _map.Height);
        Minimap = new AutomapMinimap(this, _map.Width - 1, _map.Height - 1);

        On<ShowAutomapEvent>(_ => Toggle());
        On<RevealAutomapEvent>(_ => _isMagic = true);
        On<UAlbion.Core.Events.PicturesChangedEvent>(_ => // The colours of the floors come from their pictures
        {
            _picture = null;
            _floors.Clear();
            Minimap.Refresh();
        });
        On<FastClockEvent>(_ =>
        {
            // After arriving and after loading a game
            if (!_hasLooked)
                LookAround();
            Off<FastClockEvent>();
        });
    }

    /// <summary>To be put into the scene of the dungeon, so that it isn't seen on other screens. The map itself is there during a fight or behind its large picture</summary>
    public AutomapMinimap Minimap { get; }

    AutomapId Id => new(_mapData.Id.Id);
    public PaletteId PaletteId => _map.PaletteId;
    public (int X, int Y) PartyTile => ((int)MathF.Floor(_camera.Position.X / _map.Labyrinth.TileSize.X), (int)MathF.Floor(_camera.Position.Z / _map.Labyrinth.TileSize.Z));

    protected override void Subscribed()
    {
        base.Subscribed();
        if (TryResolve<IGameState>()?.Automaps.TryGetValue(Id, out var bytes) == true && bytes != null)
            _known.Import(bytes);
    }

    /// <summary>Called whenever the party has come to another field</summary>
    public void LookAround()
    {
        _hasLooked = true;
        var (x, y) = PartyTile;
        bool hasChanged = false;
        foreach (var (kx, ky) in Exploration.Look(x, y, Exploration.Octant(_camera.Yaw), BlocksSight, IsInside))
        {
            if (!CanBeKnown(kx, ky) || _known[kx, ky])
                continue;

            _known.Set(kx, ky, true);
            hasChanged = true;
        }

        if (hasChanged && TryResolve<IGameState>() is { } state)
            state.Automaps[Id] = _known.Export();
        Minimap.Refresh();
    }

    bool IsInside(int x, int y) => x >= 1 && y >= 1 && x < _map.Width && y < _map.Height;

    // The original never notes the last column and the last row of a map
    bool CanBeKnown(int x, int y) => IsInside(x, y) && (x < _map.Width - 1 && y < _map.Height - 1 || !ReadVar(V.User.Debug.OriginalFaults));
    bool IsKnown(int x, int y) => CanBeKnown(x, y) && _known[x, y];

    /// <summary>Is there a wall that one can't look through (Vision_blocked)?</summary>
    public bool BlocksSight(int x, int y) => !IsInside(x, y) || (_map.GetWall(x, y).Item2?.Properties & Wall.WallFlags.WriteOverlay) > 0;

    void Toggle()
    {
        if (TryResolve<ISceneManager>()?.ActiveSceneId == SceneId.Automap)
        {
            _isMagic = false;
            Raise(new PopSceneEvent());
        }
        else Raise(new PushSceneEvent(SceneId.Automap));
    }

    public AutomapPicture Compose(int viewWidth = AutomapPicture.ScreenWidth)
    {
        var picture = new AutomapPicture(_map.Width - 1, _map.Height - 1, _mapData.Id.Id, viewWidth);
        for (int y = 1; y < _map.Height; y++)
            for (int x = 1; x < _map.Width; x++)
                if (IsKnown(x, y))
                    AddField(picture, x, y);

        for (int y = 1; y < _map.Height; y++)
            for (int x = 1; x < _map.Width; x++)
                if (IsKnown(x, y) && _map.GetZone(x, y) is { } zone)
                    Add(picture, x, y, SymbolOfChain(zone.Chain));

        AddPeople(picture);
        foreach (var marker in KnownPoints)
            picture.SetSymbol(marker.X, marker.Y, AutomapSymbol.GotoPoint);

        return picture;
    }

    IEnumerable<AutomapInfo> KnownPoints
    {
        get
        {
            if (_mapData.Automap == null || TryResolve<IGameState>() is not { } state)
                yield break;

            foreach (var marker in _mapData.Automap)
                if (marker != null && state.IsAutomapMarkerFound(marker.MarkerId))
                    yield return marker;
        }
    }

    void AddField(AutomapPicture picture, int x, int y)
    {
        var (floor, _) = _map.GetFloor(x, y);
        if (floor != 0)
            picture.SetFloor(x, y, floor);

        var (_, wall) = _map.GetWall(x, y);
        Add(picture, x, y, (AutomapSymbol)(wall?.AutoGfxType ?? _map.GetObject(x, y)?.AutoGraphicsId ?? 0));
    }

    void Add(AutomapPicture picture, int x, int y, AutomapSymbol symbol)
    {
        if (symbol != AutomapSymbol.Wall)
        {
            picture.SetSymbol(x, y, symbol);
            return;
        }

        int isWall(int nx, int ny) => IsKnown(nx, ny) && BlocksSight(nx, ny) ? 1 : 0;
        picture.SetWall(x, y, isWall(x, y - 1) | isWall(x + 1, y) << 1 | isWall(x, y + 1) << 2 | isWall(x - 1, y) << 3);
    }

    AutomapSymbol SymbolOfChain(ushort chain)
    {
        if (_mapData.AutomapGraphics == null || chain >= _mapData.AutomapGraphics.Length || TryResolve<IGameState>()?.IsChainDisabled(_mapData.Id, chain) == true)
            return AutomapSymbol.None;

        var symbol = (AutomapSymbol)_mapData.AutomapGraphics[chain];

        // Only magic finds traps. The original means to do the same, but shows all of them
        return symbol != AutomapSymbol.Trap || _isMagic || ReadVar(V.User.Debug.OriginalFaults) ? symbol : AutomapSymbol.None;
    }

    void AddPeople(AutomapPicture picture)
    {
        if (TryResolve<IGameState>() is not { } state)
            return;

        for (int i = 0; i < _map.Npcs.Count && i < state.Npcs.Count; i++)
        {
            var npc = state.Npcs[i];
            if (npc == null || npc.Id.IsNone || state.IsNpcDisabled(MapId.None, (byte)i) || !IsKnown(npc.X, npc.Y))
                continue;

            var symbol = npc.EventIndex != EventNode.UnusedEventId
                ? SymbolOfChain(_map.Npcs[i].Chain)
                : npc.Type switch
                {
                    NpcType.Monster => _isMagic ? AutomapSymbol.Monster : AutomapSymbol.None,
                    NpcType.Prop => (AutomapSymbol)(GroupOf(npc)?.AutoGraphicsId ?? 0),
                    _ => _isMagic ? AutomapSymbol.Person : AutomapSymbol.None,
                };

            Add(picture, npc.X, npc.Y, symbol);
        }
    }

    ObjectGroup GroupOf(NpcState npc)
    {
        int index = npc.SpriteOrGroup.Id - 1;
        return index >= 0 && index < _map.Labyrinth.ObjectGroups.Count ? _map.Labyrinth.ObjectGroups[index] : null;
    }

    public void Draw(AutomapPicture map, Span<uint> target, int width, int height, (int X, int Y) scroll, int time)
    {
        ArgumentNullException.ThrowIfNull(map);
        _picture ??= LoadPictures();
        if (_floors.Count == 0)
            LoadFloors();

        var (x, y) = PartyTile;
        bool hasCompass = ((TryResolve<IGameState>()?.ActiveItems ?? 0) & ActiveItems.Compass) != 0;
        map.Draw(target, width, height, scroll, _picture, _floors, (x, y, hasCompass ? Exploration.Octant(_camera.Yaw) : null), time);
    }

    AutomapPicture.Picture LoadPictures()
    {
        // The parchment has 40 colours of its own, everything else comes from the palette of the map
        bool isSpaceship = (_mapData.Flags & MapFlags.TorontoAutomap) != 0;
        var tiles = (IReadOnlyTexture<byte>)Assets.LoadTexture(new SpriteId(AssetType.AutomapGfx, (int)(isSpaceship ? Base.AutomapTiles.Set2 : Base.AutomapTiles.Set1)));
        var palette = Assets.LoadPalette(_map.PaletteId).GetPaletteAtTime(0).ToArray();
        var parchment = Assets.LoadPalette(isSpaceship ? Base.Palette.Unknown46 : Base.Palette.Unknown21).GetPaletteAtTime(0);
        for (int i = 152; i < 192; i++)
            palette[i] = parchment[i];

        return (number, x, y) =>
        {
            if (number >= tiles.Regions.Count)
                return 0;

            var region = tiles.GetRegionBuffer(number);
            byte index = region.Buffer[y * region.Stride + x];
            return index == 0 ? 0 : palette[index] | 0xff000000;
        };
    }

    void LoadFloors()
    {
        var colours = ReadVar(V.User.Gameplay.HdMapColours) ? new PictureColours(Assets.LoadPalette(_map.PaletteId), _map.Id) : PictureColours.AsTheyAre;
        var palette = Assets.LoadPalette(_map.PaletteId).GetPaletteAtTime(0).ToArray();
        for (int i = 0; i < _map.Labyrinth.FloorAndCeilings.Count; i++)
            if (_map.Labyrinth.FloorAndCeilings[i] is { } floor && Shrink(colours.Of(Assets.LoadTexture(floor.SpriteId)), palette) is { } picture)
                _floors[i + 1] = picture;
    }

    /// <summary>A floor picture in the size of a field, also from one in a higher resolution</summary>
    public static uint[] Shrink(ITexture floor, uint[] palette)
    {
        if (floor is not { Regions.Count: > 0 })
            return null;

        var region = floor.Regions[0];
        Func<int, int, uint> pixel = floor switch
        {
            PaletteShadedTexture shaded => (x, y) => PaletteShadedTexture.Shade(at(shaded, x, y), palette),
            IReadOnlyTexture<uint> colours => (x, y) => at(colours, x, y),
            IReadOnlyTexture<byte> indices => (x, y) => palette[at(indices, x, y)],
            _ => null
        };

        return pixel == null ? null : AutomapPicture.Shrink(region.Width, region.Height, pixel);
        static T at<T>(IReadOnlyTexture<T> texture, int x, int y) where T : unmanaged
        {
            var buffer = texture.GetRegionBuffer(0);
            return buffer.Buffer[y * buffer.Stride + x];
        }
    }

    public IText Describe(AutomapSymbol symbol, int x, int y)
    {
        var formatter = Resolve<ITextFormatter>();
        if (symbol == AutomapSymbol.None)
            return null;

        if (symbol != AutomapSymbol.GotoPoint)
            return formatter.Format((TextId)(Base.SystemText)((int)Base.SystemText.Automap_RiddleMouth + (int)symbol - (int)AutomapSymbol.RiddleMouth));

        // The names in the map itself are only notes of the authors, those for the player are the blocks of its first text
        int number = _mapData.Automap.FindIndex(p => p.X == x && p.Y == y);
        return number < 0 ? null : formatter.Block((BlockId)number).Format(new StringId(_mapData.Id.ToMapText(), 0));
    }

    public bool Travel(int x, int y)
    {
        foreach (var point in KnownPoints)
        {
            if (point.X != x || point.Y != y)
                continue;

            if (Resolve<ISceneManager>().ActiveSceneId == SceneId.Automap)
                Toggle(); // First back to the view, the eyes are asleep while the map is open

            Raise(new PartyJumpEvent(x, y)); // No step, so nothing happens on the field
            Raise(new CameraJumpEvent(x, y));
            Raise(new PartyTurnEvent((Direction)(point.Direction & 3)));
            return true;
        }

        return false;
    }
}
