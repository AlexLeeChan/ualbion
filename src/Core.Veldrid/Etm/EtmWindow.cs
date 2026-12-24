using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using Veldrid;

namespace UAlbion.Core.Veldrid.Etm;

/// <summary>
/// The tiles of one pass: first everything opaque, later walls with holes and coloured glass, from the back to the front.
/// </summary>
public class EtmWindow : Component, IRenderable
{
    readonly bool _transparent;
    int _version;
    Vector3 _lastSortCamera = new(float.NaN, float.NaN, float.NaN);
    float[] _sortDist;
    int _tileCount;
    ushort[] _active;

    public string Name { get; }
    public DrawLayer RenderOrder { get; }
    public MultiBuffer<DungeonTile> ActiveInstances { get; }
    public ExtrudedTilemap Tilemap { get; }
    public int ActiveCount { get; private set; }
    int PassCount => _transparent ? 2 : 1;
    internal bool IsTransparent => _transparent;

    public EtmWindow(string name, ExtrudedTilemap tilemap, int maxCount, bool transparent)
    {
        _transparent = transparent;
        Name = name;
        RenderOrder = transparent ? DrawLayer.TranslucentTerrain : DrawLayer.OpaqueTerrain;
        Tilemap = tilemap ?? throw new ArgumentNullException(nameof(tilemap));
        ActiveInstances = new MultiBuffer<DungeonTile>(PassCount * maxCount, BufferUsage.VertexBuffer, $"B:EtmActive_{name}");
        _active = new ushort[maxCount];
        _tileCount = maxCount;
        AttachChild(ActiveInstances);
        On<PrepareFrameEvent>(_ =>
        {
            if (_version < Tilemap.Version)
            {
                _version = Tilemap.Version;

                if (Tilemap.TileCount * PassCount != ActiveInstances.Count)
                {
                    ActiveInstances.Resize(Tilemap.TileCount * PassCount);
                    _active = new ushort[Tilemap.TileCount];
                }

                int j = 0;
                for (int i = 0; i < Tilemap.TileCount; i++)
                {
                    bool isTransparent = (Tilemap.Tiles[i].Flags & DungeonTileFlags.Transparent) != 0;
                    if (isTransparent == _transparent)
                        _active[j++] = (ushort)i;
                }

                _tileCount = j;
                CopyTiles();
                _lastSortCamera = new Vector3(float.NaN, float.NaN, float.NaN); // force a re-sort of the new set
            }

            // #28: translucent terrain must blend back-to-front, so the alpha window is kept sorted
            // far-to-near by tile distance to the camera (re-sorted only when the camera actually
            // moves). The opaque window is left in index order on purpose: the depth buffer makes its
            // draw order irrelevant to correctness, and sorting the whole opaque grid every frame would
            // cost more than the early-z it could buy. Frustum/occlusion culling is intentionally not
            // done - in a small bounded dungeon grid it's pure overhead (the original author's TODO
            // asked "worth bothering?"; for this geometry size the answer is no).
            if (_transparent && _tileCount > 1)
                SortFarToNear();
        });
    }

    void CopyTiles()
    {
        var tiles = Tilemap.Tiles;
        var instances = ActiveInstances.Borrow();
        int count = 0;
        for (int i = 0; i < _tileCount; i++)
        {
            int index = _active[i];
            var tile = tiles[index];
            tile.Flags |= (DungeonTileFlags)((uint)index << 16);
            var backSides = _transparent && Tilemap.HasBackSides && tile.Wall != 0 ? FindOpenSides(index, tiles) : 0;
            if (backSides != 0) // Behind what one sees through it
                instances[count++] = tile with { Flags = tile.Flags | backSides };

            instances[count++] = tile;
        }

        ActiveCount = count;
    }

    DungeonTileFlags FindOpenSides(int index, ReadOnlySpan<DungeonTile> tiles)
    {
        int width = (int)Tilemap.Properties.Width;
        int x = index % width;
        DungeonTileFlags result = 0;
        if (index >= width && tiles[index - width].Wall == 0) result |= DungeonTileFlags.BackNorth;
        if (index + width < tiles.Length && tiles[index + width].Wall == 0) result |= DungeonTileFlags.BackSouth;
        if (x > 0 && tiles[index - 1].Wall == 0) result |= DungeonTileFlags.BackWest;
        if (x < width - 1 && tiles[index + 1].Wall == 0) result |= DungeonTileFlags.BackEast;
        return result;
    }

    void SortFarToNear()
    {
        var camera = TryResolve<ICameraProvider>()?.Camera;
        if (camera == null)
            return;

        var cam = camera.Position;
        if (cam == _lastSortCamera)
            return; // camera hasn't moved since the last sort - the order still holds

        var props = Tilemap.Properties;
        uint width = props.Width;
        if (width == 0)
            return;

        var origin = new Vector3(props.Origin.X, props.Origin.Y, props.Origin.Z);
        var hs = new Vector3(props.HorizontalSpacing.X, props.HorizontalSpacing.Y, props.HorizontalSpacing.Z);
        var vs = new Vector3(props.VerticalSpacing.X, props.VerticalSpacing.Y, props.VerticalSpacing.Z);

        int n = _tileCount;
        if (_sortDist == null || _sortDist.Length < n) 
            _sortDist = new float[n];

        for (int k = 0; k < n; k++)
        {
            int tile = _active[k];
            int tx = (int)(tile % width);
            int ty = (int)(tile / width);
            var pos = origin + tx * hs + ty * vs;
            _sortDist[k] = -Vector3.DistanceSquared(pos, cam); // negative => Array.Sort ascending gives far-to-near
        }

        Array.Sort(_sortDist, _active, 0, n);
        CopyTiles();
        _lastSortCamera = cam;
    }
}