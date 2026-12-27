using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UAlbion.Api.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game;

public static class NightPalettes // TODO: Load from config / asset instead
{
    static readonly Lock SyncRoot = new();
    static readonly Dictionary<PaletteId, PaletteId> Mapping = [];

    public static bool TryGetValue(PaletteId dayPaletteId, out PaletteId nightPaletteId)
    {
        lock (SyncRoot)
            return Mapping.TryGetValue(dayPaletteId, out nightPaletteId);
    }

    public static void Map(PaletteId dayPaletteId, PaletteId nightPaletteId)
    {
        lock (SyncRoot)
            Mapping[dayPaletteId] = nightPaletteId;
    }

    /// <summary>
    /// The colours of the night, or null if a palette has none: then the night only takes away light (Init_map_palette). What moves by day
    /// also moves by night, whatever the other palette says.
    /// </summary>
    public static IPalette Load(PaletteId dayPaletteId, IPalette day, IAssetManager assets)
    {
        if (!TryGetValue(dayPaletteId, out var nightPaletteId) || assets?.LoadPalette(nightPaletteId) is not { } night || day is not AlbionPalette colours)
            return null;

        return night.AnimatedEntries.SequenceEqual(day.AnimatedEntries) ? night : new AlbionPalette(night.Id, night.Name, night.Entries, colours.Ranges.ToList());
    }

    static NightPalettes()
    { // Add base palettes
        Map(Base.Palette.JirinaarDay, Base.Palette.JirinaarNight);
        Map(Base.Palette.BelovenoDay, Base.Palette.BelovenoNight);
        Map(Base.Palette.DesertDay, Base.Palette.DesertNight);
        Map(Base.Palette.FirstIslandDay, Base.Palette.OutdoorsNight);
        Map(Base.Palette.SecondIslandDay, Base.Palette.OutdoorsNight);
        Map(Base.Palette.Unknown14, Base.Palette.BelovenoNight);
        Map(Base.Palette.BelovenoDusk, Base.Palette.BelovenoNight);
        // All others keep their colours and only get darker
        // Not those of the fights: they belong to pictures of their own, see CombatManager
    }
}