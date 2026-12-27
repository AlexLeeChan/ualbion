using System;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Core;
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
    int _daylight = Daylight.Full;
    DateTime _daylightTime;

    /// <summary>0 = the colours of the day, 1 = those of the night, beyond that towards black (2)</summary>
    public float Blend => _darkness > 0 ? _darkness : HasDaylight ? Daylight.Blend(_daylight, Night != null) : 0;

    /// <summary>
    /// The hour only counts on maps with the light of the day, and only for the colours of the map itself: neither fights nor the backpack
    /// get dark. Which palette it is doesn't matter, some lands have no other colours by night, but it gets dark there as well.
    /// </summary>
    bool HasDaylight =>
        TryResolve<IMapManager>()?.Current?.MapData is { } map
        && map.PaletteId == _paletteId
        && TryResolve<IGameState>() is { Loaded: true, MapLight: MapLightingMode.DayNightCycle };

    /// <summary>
    /// In the open the light changes little by little. In 3D it follows the hour, and wherever hours have gone by at once
    /// (Update_map_palette, Reset_map_palette_blending).
    /// </summary>
    void UpdateDaylight(bool atOnce)
    {
        if (TryResolve<IGameState>() is not { Loaded: true } state)
            return;

        int target = Daylight.At(state.Time.Hour);
        bool isJump = (state.Time - _daylightTime).Duration() > TimeSpan.FromSeconds(3 * GameTime.SecondsPerStep);
        _daylightTime = state.Time;
        _daylight = atOnce || isJump || TryResolve<IMapManager>()?.Current?.MapData is { MapType: MapType.ThreeD }
            ? target
            : _daylight + Math.Clamp(target - _daylight, -Daylight.ChangePerStep, Daylight.ChangePerStep);
    }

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
        On<HourElapsedEvent>(_ =>
        {
            UpdateDarkness();
            if (TryResolve<IClock>() is { IsRunning: false }) // Somebody waits or sleeps
                UpdateDaylight(true);
        });
        On<StepElapsedEvent>(_ => UpdateDaylight(false));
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
        UpdateDaylight(true);
    }

    void LoadNightPalette(PaletteId paletteId)
    {
        Night = NightPalettes.Load(paletteId, Day, Assets);
    }
}
