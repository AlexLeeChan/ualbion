using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.Entities.Map2D;

public class LogicalMap2D : LogicalMap
{
    readonly MapData2D _mapData;
    readonly IList<Block> _blockList;

    public LogicalMap2D(
        IAssetManager assetManager,
        MapData2D mapData,
        MapChangeCollection tempChanges,
        MapChangeCollection permChanges) : base(mapData, tempChanges, permChanges)
    {
        ArgumentNullException.ThrowIfNull(assetManager);
        _mapData = mapData ?? throw new ArgumentNullException(nameof(mapData));
        TileData = assetManager.LoadTileData(_mapData.TilesetId);
        _blockList = assetManager.LoadBlockList(_mapData.TilesetId.ToBlockList());
        UseSmallSprites = TileData.UseSmallGraphics;
    }

    public bool UseSmallSprites { get; }
    public TilesetData TileData { get; }
    public Vector2 TileSize { get; set; } // TODO: Tidy up how this gets initialised

    public MapTile[] RawTiles => _mapData.Tiles;
    public IEventSet EventSet => _mapData;

    public TileData GetUnderlay(int x, int y) => GetUnderlay(Index(x, y));
    public TileData GetUnderlay(int index)
    {
        if (index < 0 || index >= _mapData.Tiles.Length)
            return null;

        int tileIndex = _mapData.Tiles[index].Underlay;
        // Upper bound check: map cells can hold out-of-range tile ids (e.g. a script
        // ChangeUnderlay with value 0 wraps to 0xFFFF) — treat as "no tile" rather than
        // letting NPC movement queries crash the game.
        return tileIndex >= 1 && tileIndex < TileData.Tiles.Count ? TileData.Tiles[tileIndex] : null;
    }

    public TileData GetOverlay(int x, int y) => GetOverlay(Index(x, y));
    public TileData GetOverlay(int index)
    {
        if (index < 0 || index >= _mapData.Tiles.Length)
            return null;

        int tileIndex = _mapData.Tiles[index].Overlay;
        return tileIndex > 1 && tileIndex < TileData.Tiles.Count ? TileData.Tiles[tileIndex] : null;
    }

    public Passability GetPassability(int index)
    {
        if (index < 0 || index >= _mapData.Tiles.Length)
            return Passability.Solid;

        var underlay = GetUnderlay(index);
        var overlay = GetOverlay(index);

        return overlay == null || overlay.UseUnderlayFlags 
            ? underlay?.Collision ?? 0 
            : overlay.Collision;
    }

    // The events count as the original does: 12 bits, 0 and 1 both mean that nothing is there. 0 is what becomes of a thing that was taken from a table.
    // It must not turn into 65535: the graphics card looks up every number and drew the first picture of the tileset over the table
    static ushort ToTile(ushort value) => (ushort)Math.Max((value & 0xfff) - 1, 0);

    protected override void ChangeUnderlay(byte x, byte y, ushort value)
    {
        var index = Index(x, y);
        if (index < 0 || index >= _mapData.Tiles.Length)
        {
            Error($"Tried to update invalid underlay index {index} (max {_mapData.Tiles.Length}");
        }
        else
        {
            _mapData.Tiles[index].Underlay = ToTile(value);
            OnDirty(x, y, IconChangeType.Underlay);
        }
    }

    protected override void ChangeOverlay(byte x, byte y, ushort value)
    {
        var index = Index(x, y);
        if (index < 0 || index >= _mapData.Tiles.Length)
        {
            Error($"Tried to update invalid overlay index {index} (max {_mapData.Tiles.Length}");
        }
        else
        {
            _mapData.Tiles[index].Overlay = ToTile(value);
            OnDirty(x, y, IconChangeType.Overlay);
        }
    }

    protected override void PlaceBlock(byte x, byte y, bool overwrite, ChangeIconLayers layers, ushort blockId)
    {
        if (blockId >= _blockList.Count)
        {
            Error($"Tried to set out-of-range block {blockId} (max id {_blockList.Count-1})");
            return;
        }

        var block = _blockList[blockId];
        for (int j = 0; j < block.Height; j++)
        {
            for (int i = 0; i < block.Width; i++)
            {
                if (!IsInside(x + i, y + j)) // Otherwise it would go on at the other side of the map
                    continue;

                var targetIndex = Index(x + i, y + j);
                var targetBlockIndex = j * block.Width + i;

                ushort newUnderlay = block.Tiles[targetBlockIndex].Underlay;
                if ((layers & ChangeIconLayers.Underlay) != 0 && (overwrite || newUnderlay > 1))
                {
                    _mapData.Tiles[targetIndex].Underlay = newUnderlay;
                    OnDirty(x + i, y + j, IconChangeType.Underlay);
                }

                ushort newOverlay = block.Tiles[targetBlockIndex].Overlay;
                if ((layers & ChangeIconLayers.Overlay) != 0 && (overwrite || newOverlay > 1))
                {
                    _mapData.Tiles[targetIndex].Overlay = newOverlay;
                    OnDirty(x + i, y + j, IconChangeType.Overlay);
                }
            }
        }
    }
}