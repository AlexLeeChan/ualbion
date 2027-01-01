using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game;

/// <summary>
/// The colours of HD pictures in a certain place, see <see cref="PaletteShadedTexture.For"/>. Everything else, also all pictures of the original, stays as it is.
/// </summary>
/// <param name="Palette">Null: as they are, also if the player wants the old rule (V.User.Gameplay.HdMapColours)</param>
/// <param name="Map">None in a fight</param>
public readonly record struct PictureColours(IPalette Palette, MapId Map)
{
    public static readonly PictureColours AsTheyAre;

    /// <summary>
    /// Pictures that the palette of a map spoils, in the original as well: somebody used a picture on a map whose palette has quite different colours at the same numbers.
    /// The HD pictures keep the colours they were painted with there. Each was chosen by eye. Whatever only looks strange, e.g. the blue plants of a dream, is not here
    /// </summary>
    static readonly HashSet<(AssetId Picture, MapId Map, PaletteId Palette)> Spoiled = [.. Find()];

    static IEnumerable<(AssetId, MapId, PaletteId)> Find()
    {
        static (AssetId, MapId, PaletteId) on(Base.Map map, Base.Palette palette, AssetId picture) => (picture, (MapId)map, (PaletteId)palette);
        yield return on(Base.Map.DeviceMaker3D3, (Base.Palette)13, (MapObjectId)Base.DungeonObject.BeardyCelt2); // White specks on the apron, and dark ones on the sleeves

        // The sky in bands of pink, violet and bright green
        yield return on((Base.Map)106, Base.Palette.Argim, (SpriteId)Base.DungeonBackground.EarlyGameS);
        yield return on((Base.Map)106, Base.Palette.Argim, (MapObjectId)Base.DungeonObject.Skybox);
        yield return on((Base.Map)106, Base.Palette.Argim, (MapObjectId)Base.DungeonObject.Skybox2);

        // Bright green and blue dots all over the stones. Two of these would do, but then they wouldn't match the rest of the cave
        yield return on(Base.Map.Unnamed9, (Base.Palette)14, (SpriteId)Base.Floor.DirtToStoneT);
        yield return on(Base.Map.Unnamed9, (Base.Palette)14, (SpriteId)Base.Floor.DirtToStoneTL);
        yield return on(Base.Map.Unnamed9, (Base.Palette)14, (SpriteId)Base.Wall.Unknown72);
        yield return on(Base.Map.Unnamed9, (Base.Palette)14, (MapObjectId)Base.DungeonObject.Stalagmactite);
    }

    /// <summary>It is shown with the palette of the map. Monsters have that of the fight</summary>
    public static bool DependsOnMap(AssetId id) => id.Type is AssetType.Wall or AssetType.WallOverlay or AssetType.Floor or AssetType.Object3D or AssetType.BackgroundGfx;

    public static bool IsSpoiled(AssetId picture, MapId map, PaletteId palette) => Spoiled.Contains((picture, map, palette));
    public static IReadOnlyCollection<(AssetId Picture, MapId Map, PaletteId Palette)> AllSpoiled => Spoiled;

    public ITexture Of(ITexture picture) => Palette != null && picture is PaletteShadedTexture shaded
        ? shaded.For(Palette, IsSpoiled(shaded))
        : picture;

    /// <summary>Null if that is still to be worked out</summary>
    public ITexture Find(ITexture picture) => Palette != null && picture is PaletteShadedTexture shaded ? shaded.Find(Palette, IsSpoiled(shaded)) : picture;
    bool IsSpoiled(PaletteShadedTexture picture) => picture.Id is { } id && IsSpoiled(AssetId.FromUInt32(id.ToUInt32()), Map, PaletteId.FromUInt32(Palette.Id));

    /// <summary>By several threads, before somebody needs them one after the other</summary>
    public static void Prepare(IEnumerable<(ITexture Picture, PictureColours Colours)> pictures, bool isQuiet, CancellationToken token)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, isQuiet ? 4 : 8), CancellationToken = token };
        var wanted = Partitioner.Create(pictures.Where(x => x.Colours.Palette != null && x.Picture is PaletteShadedTexture), EnumerablePartitionerOptions.NoBuffering); // In this order
        Parallel.ForEach(wanted, options, x => QuietWork.Do(isQuiet, () => x.Colours.Of(x.Picture)));
    }
}
