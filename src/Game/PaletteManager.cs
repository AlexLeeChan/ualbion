using System;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Magic;
using UAlbion.Game.State;

namespace UAlbion.Game;

public class PaletteManager : GameServiceComponent<IPaletteManager>, IPaletteManager
{
    public IPalette Day { get; private set; }
    public IPalette Night { get; private set; }
    public int Frame { get; private set; }
    PaletteId _paletteId;
    float _darkness;

    public float Blend
    {
        get
        {
            if (_darkness > 0)
                return _darkness;

            var state = TryResolve<IGameState>();
            // Day/night cycling is gated on the MAP's lighting mode (mapFlags & 3 ==
            // DayNightCycle), not on whether the palette happens to be in the night-palette
            // table — so dungeons/shops never darken, and every outdoor map does.
            if (state == null || Night == null || !IsDayNightMap())
                return 0;

            var daysElapsed = (float)state.Time.TimeOfDay.TotalDays; // how far through the day we are (0..1)
            return MathF.Cos(daysElapsed * MathF.PI * 2) * 0.5f + 0.5f;
        }
    }

    bool IsDayNightMap() =>
        TryResolve<IMapManager>()?.Current?.MapData != null
        && TryResolve<IGameState>()?.MapLight == MapLightingMode.DayNightCycle;

    /// <summary>
    /// Flat maps don't have light sources: when it is dark, all colours of the map move towards black depending
    /// on the light the party has with it. The colours of the user interface stay as they are.
    /// </summary>
    void UpdateDarkness()
    {
        var map = TryResolve<IMapManager>()?.Current?.MapData;
        var state = TryResolve<IGameState>();
        bool isDark = map != null
            && state?.Loaded == true
            && map.MapType != MapType.ThreeD
            && map.PaletteId == _paletteId
            && state.MapLight == MapLightingMode.AlwaysDark;

        float darkness = isDark ? 1.0f - DungeonLighting.EffectiveLight(state, TryResolve<IParty>(), map, Assets) / 100.0f : 0;
        if (darkness > 0 && _darkness == 0)
            Night = BuildBlackPalette((AlbionPalette)Day);
        else if (darkness == 0 && _darkness > 0)
            LoadNightPalette(_paletteId);

        _darkness = darkness;
    }

    static AlbionPalette BuildBlackPalette(AlbionPalette day)
    {
        var entries = day.Entries.ToArray();
        for (int i = 1; i < 192; i++)
            entries[i] = ApiUtil.PackColor(0, 0, 0, 0xff);
        return new AlbionPalette(day.Id, "Black", entries, day.Ranges.ToList());
    }

    public PaletteManager()
    {
        On<LoadPaletteEvent>(e => SetPalette(e.PaletteId));
        On<SlowClockEvent>(_ => Frame++);
        On<DungeonLightChangedEvent>(_ => UpdateDarkness());
        On<InventoryChangedEvent>(_ => UpdateDarkness());
        On<HourElapsedEvent>(_ => UpdateDarkness());
        On<PartyChangedEvent>(_ => UpdateDarkness());
        On<MapInitEvent>(_ => UpdateDarkness());
        After<SetPartyLeaderEvent>(_ => UpdateDarkness()); // Iskai see better in the dark
        On<LoadRawPaletteEvent>(e =>
        {
            Day = new AlbionPalette(0, "Raw", e.Entries);
            Night = null;
            _darkness = 0;
            _paletteId = PaletteId.None;
        });
    }

    protected override void Subscribed()
    {
        base.Subscribed();
        if (Day == null)
            SetPalette(Base.Palette.Common);
    }

    void SetPalette(PaletteId paletteId)
    {
        var day = Assets.LoadPalette(paletteId);
        if (day == null)
        {
            Error($"Palette ID {paletteId} could not be loaded!");
            return;
        }

        Day = day;
        _darkness = 0;
        _paletteId = paletteId;
        LoadNightPalette(paletteId);
        UpdateDarkness();
    }

    void LoadNightPalette(PaletteId paletteId)
    {
        // Specific day→night mapping if one exists; otherwise, for an outdoor day/night map,
        // fall back to the generic OutdoorsNight so later regions (whose exact night palette
        // isn't in the table) still darken instead of staying bright all night. Indoor/dungeon
        // maps get no night palette (Blend also gates them out via IsDayNightMap).
        if (NightPalettes.TryGetValue(paletteId, out var nightPaletteId))
            Night = Assets.LoadPalette(nightPaletteId);
        else if (IsDayNightMap() && TryResolve<IMapManager>()?.Current?.MapData.PaletteId == paletteId) // Neither fights nor the backpack get dark
            Night = Assets.LoadPalette(Base.Palette.OutdoorsNight);
        else
            Night = null;

        if (Night != null)
        {
            ApiUtil.Assert(Day.AnimatedEntries.SequenceEqual(Night.AnimatedEntries),
                "Expected day and night palettes to have identical animated entries!" +
                $" Day palette {Day.Id} had entries [ {string.Join(", ", Day.AnimatedEntries)} ] and " +
                $"Night palette {Night.Id} had entries [ {string.Join(", ", Night.AnimatedEntries)} ]");
        }
    }
}
