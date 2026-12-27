using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;

namespace UAlbion.Game.Entities.Map2D;

public class MapRenderable2D : Component
{
    readonly LogicalMap2D _logicalMap;
    readonly IGameFactory _factory;
    IMapLayer _mapLayer;
    int _mapFrame;

    public MapRenderable2D(LogicalMap2D logicalMap, ITileGraphics tileset, IGameFactory factory, Vector2 tileSize)
    {
        ArgumentNullException.ThrowIfNull(tileset);
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _logicalMap = logicalMap ?? throw new ArgumentNullException(nameof(logicalMap));
        TileSize = tileSize;

        _mapLayer = AttachChild(factory.CreateMapLayer(logicalMap, tileset, tileSize));

        On<ToggleUnderlayEvent>(_ => _mapLayer.IsUnderlayActive = !_mapLayer.IsUnderlayActive);
        On<ToggleOverlayEvent>(_ => _mapLayer.IsOverlayActive = !_mapLayer.IsOverlayActive);
        After<DebugFlagEvent>(_ => _mapLayer.DebugFlags = ReadVar(V.User.Debug.DebugFlags));

        On<SlowClockEvent>(_ => _mapLayer.FrameNumber = ++_mapFrame);
    }

    /// <summary>The same map with other pictures</summary>
    public void SetTileset(ITileGraphics tileset)
    {
        var old = _mapLayer;
        var (underlay, overlay, highlight) = (old.IsUnderlayActive, old.IsOverlayActive, old.HighlightIndex);
        RemoveChild(old); // First, so that there are never two of them on the graphics card
        _mapLayer = AttachChild(_factory.CreateMapLayer(_logicalMap, tileset, TileSize));
        _mapLayer.HighlightIndex = highlight;
        if (!IsSubscribed) // It gets the rest when the map comes back
            return;

        _mapLayer.DebugFlags = ReadVar(V.User.Debug.DebugFlags);
        (_mapLayer.IsUnderlayActive, _mapLayer.IsOverlayActive, _mapLayer.FrameNumber) = (underlay, overlay, _mapFrame);
    }

    public Vector2 TileSize { get; }
    public PaletteId Palette => _logicalMap.PaletteId;

    public void SetHighlightIndex(int? index)
    {
        _mapLayer.HighlightIndex = index;
        // _overlay.HighlightIndex = index;
    }

    protected override void Subscribed()
    {
        _mapLayer.DebugFlags = ReadVar(V.User.Debug.DebugFlags);
        Raise(new LoadPaletteEvent(Palette));
        _logicalMap.Dirty += OnLogicalMapDirty;
    }

    void OnLogicalMapDirty(object _, DirtyTileEventArgs args)
    {
        if (args.Type is IconChangeType.Underlay or IconChangeType.Overlay)
        {
            var index = _logicalMap.Index(args.X, args.Y);
            _mapLayer.SetTile(index, _logicalMap.RawTiles[index]);
        }
    }

    protected override void Unsubscribed()
    {
        _logicalMap.Dirty -= OnLogicalMapDirty;
    }
}
