using System;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Game.State;

namespace UAlbion.Game.Magic;

/// <summary>
/// The original's dungeon light formula (RE 5C, fcn.0001473c): light mode = mapFlags & 3.
/// Mode 1 (dungeon) → light = min(100, MAX(Light-spell pct, party light-item total)),
/// +25 when the leader is an Iskai (clamped 100). Modes 0/2 → always 100.
/// The light-item total is the SUM of the Activate byte over every LightSource (type 22)
/// item in any member's equipment or backpack, capped at 100 (fcn.00038f24).
/// </summary>
public static class DungeonLighting
{
    public static int PartyLightItemTotal(IParty party, IAssetManager assets)
    {
        if (party == null || assets == null)
            return 0;
        int total = 0;
        foreach (var member in party.StatusBarOrder)
        {
            var inv = member?.Effective?.Inventory;
            if (inv == null)
                continue;
            foreach (var slot in inv.EnumerateAll())
            {
                if (slot == null || slot.Item.Type != AssetType.Item)
                    continue;
                var item = assets.LoadItem(slot.Item);
                if (item?.TypeId == ItemType.LightSource)
                    total += item.Activate;
                if (total >= 100)
                    return 100;
            }
        }
        return total;
    }

    /// <summary>
    /// The pure light combination (no DI): outside dungeon mode (mapFlags &amp; 3 != 1) it's
    /// always full daylight; in mode 1 it's min(100, max(spellPct, lightItemTotal)) plus the
    /// +25 Iskai night-sight bonus, clamped to 100.
    /// </summary>
    public static int EffectiveLight(int mode, int spellPct, int lightItemTotal, bool isIskaiLeader)
    {
        if (mode != 1)
            return 100; // outdoor / non-dungeon lighting

        int light = Math.Min(100, Math.Max(spellPct, lightItemTotal));
        if (isIskaiLeader)
            light = Math.Min(100, light + 25);
        return light;
    }

    public static int EffectiveLight(IGameState state, IParty party, IMapData map, IAssetManager assets)
        => EffectiveLight(
            state != null ? (int)state.MapLight : map != null ? (int)map.Flags & 3 : 0,
            state?.AmbientLightSpellPct ?? 0,
            PartyLightItemTotal(party, assets),
            state?.Leader?.Race == PlayerRace.Iskai);

    const int FullDarkness = 4096 - 3000;

    /// <summary>
    /// How quickly things fade with the distance (Get_target_shade_factor), 0 = not at all. Half of the strongest light gives more
    /// than half of the effect. A quarter of the view is left without any light.
    /// </summary>
    /// <param name="mapFactor">In full light, from the labyrinth data</param>
    /// <param name="light">Strength of the light in percent, see <see cref="EffectiveLight(int, int, int, bool)"/></param>
    public static int ShadeFactor(int mapFactor, int light)
    {
        int best = Math.Max(0, FullDarkness - mapFactor);
        int effect = (light * light / -200 + light) * (best * 3 / 4 / 50) + best / 4;
        return FullDarkness - Math.Clamp(effect, 0, FullDarkness - 1);
    }

    /// <summary>For the state of the light at the moment. Only dark maps depend on what the party carries</summary>
    public static int ShadeFactor(int mapFactor, IGameState state, IParty party, IMapData map, IAssetManager assets, int extraLight)
    {
        var mode = state != null ? (int)state.MapLight : map != null ? (int)map.Flags & 3 : 0;
        return mode != 1
            ? Math.Min(mapFactor, FullDarkness)
            : ShadeFactor(mapFactor, Math.Clamp(EffectiveLight(state, party, map, assets) + extraLight, 0, 100));
    }

    /// <summary>Query 0x21 semantics: light enough unless dungeon-lit and below 25.</summary>
    public static bool IsLightEnough(int mode, int spellPct, int lightItemTotal, bool isIskaiLeader)
        => EffectiveLight(mode, spellPct, lightItemTotal, isIskaiLeader) >= 25;

    public static bool IsLightEnough(IGameState state, IParty party, IMapData map, IAssetManager assets)
        => EffectiveLight(state, party, map, assets) >= 25;
}
