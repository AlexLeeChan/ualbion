using System;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>What <see cref="Walk2D"/> has to know about a 2D map. The squares count from 1 to Width - 1 and Height - 1</summary>
public interface IGround2D
{
    int Width { get; }
    int Height { get; }
    /// <summary>In houses, towns and ships people stand on two squares</summary>
    bool HasLargeFigures { get; }
    /// <summary>Of the overlay, unless it leaves the matter to the underlay. None outside of the map</summary>
    TileFlags GetFlags(int x, int y);
    /// <summary>The party doesn't count, others may come to its square</summary>
    bool IsSomebodyAt(int x, int y, IMovementState except);
    /// <summary>Is there something that hides whoever is behind it?</summary>
    bool CanPassBehind(int x, int y);
    /// <summary>Is there something low that leaves the lower corner of its square free?</summary>
    bool CanPassInFront(int x, int y, bool isRightCorner);
}

public class Ground2D(LogicalMap2D map, ITileGraphics graphics, Func<int, int, IMovementState, bool> isSomebodyAt) : ServiceComponent<IGround2D>, IGround2D
{
    public int Width => map.Width;
    public int Height => map.Height;
    public bool HasLargeFigures => !map.UseSmallSprites;
    public bool IsSomebodyAt(int x, int y, IMovementState except) => isSomebodyAt?.Invoke(x, y, except) == true;
    bool Contains(int x, int y) => x >= 1 && y >= 1 && x < Width && y < Height;

    public TileFlags GetFlags(int x, int y)
    {
        if (!Contains(x, y))
            return TileFlags.None;

        var overlay = map.GetOverlay(x, y);
        var tile = overlay is { UseUnderlayFlags: false } ? overlay : map.GetUnderlay(x, y);
        return tile?.RawFlags ?? TileFlags.None;
    }

    public bool CanPassBehind(int x, int y) =>
        Contains(x, y) && (map.GetUnderlay(x, y)?.Layer > 0 || map.GetOverlay(x, y)?.Layer > 0);

    public bool CanPassInFront(int x, int y, bool isRightCorner) =>
        Contains(x, y)
        && map.GetOverlay(x, y) is { } overlay
        && (int)overlay.Layer <= 1
        && !((int?)map.GetUnderlay(x, y)?.Layer > 1)
        && IsCornerTransparent(overlay, isRightCorner);

    bool IsCornerTransparent(TileData tile, bool isRightCorner)
    {
        if (graphics?.Texture is not { } texture || tile.ImageNumber >= texture.Regions.Count)
            return false;

        var region = graphics.GetRegion(tile.ImageNumber, 0);
        int index = region.PixelOffset + (region.Height - 1) * texture.Width + (isRightCorner ? region.Width - 1 : 0);
        return texture switch
        {
            PaletteShadedTexture shaded => PaletteShadedTexture.PaletteIndex(shaded.PixelData[index]) == 0,
            IReadOnlyTexture<uint> colours => colours.PixelData[index] >> 24 == 0,
            IReadOnlyTexture<byte> indices => indices.PixelData[index] == 0,
            _ => false
        };
    }
}
