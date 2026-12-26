using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;

namespace UAlbion.Game.State;

/// <summary>
/// A saved game says who is absent and which event chains are off, map by map, beginning with map 1. Until December 2026 we began
/// with map 0, so everything was one map too far. Games that are saved now have a mark, see <see cref="SavedGame.IsFlagPlaceKnown"/>.
///
/// Older ones of ours can't be told from those of the original by their form, but by what the flags say: only certain people can
/// disappear and only certain chains can be switched off, as an event has to do it, or a fight. For most flags only one of the two
/// readings is possible then. That goes for what happens on the Toronto when a game begins: two people are away at once, and soon a
/// chain is off for good. So every game that was begun in the original can be recognised, and whatever says nothing is ours.
///
/// If somebody went on with a game of the original in one of our older versions, it has both kinds. Then each flag counts for
/// itself, and those that make sense either way are cleared: a beaten monster may be back, but nobody is missing.
/// </summary>
public sealed class MapFlagRepair
{
    enum Reading { Unknown, Right, TooFar }

    readonly Dictionary<int, BaseMapData> _maps = [];
    readonly FlagRules _people = new();
    readonly FlagRules _chains = new();
    readonly HashSet<(int From, int To)> _copies = [];

    /// <summary>What can be switched off at all</summary>
    sealed class FlagRules
    {
        public HashSet<(int Map, int Number)> Known { get; } = [];
        public HashSet<int> OnSomeMap { get; } = []; // The event doesn't say where, and it isn't on a map itself
        public HashSet<(int Map, int Number)> OnlyInOriginal { get; } = [];
    }

    /// <returns>What was done, or null if there was nothing to do</returns>
    public static string Repair(SavedGame game, IAssetManager assets)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(assets);
        if (game.IsFlagPlaceKnown)
            return null;

        if (game.AbsentPeople.Any() || game.DisabledChains.Any())
            return new MapFlagRepair(assets).Apply(game);

        game.IsFlagPlaceKnown = true;
        return null;
    }

    /// <summary>
    /// Whether a game without a mark is from one of our first versions, for certain: something in it can't be from the original, and there is nothing that
    /// can only be from there. A game that was begun there always has something of the latter kind
    /// </summary>
    internal static bool IsOurs(SavedGame game, IAssetManager assets)
    {
        if (!game.AbsentPeople.Any() && !game.DisabledChains.Any())
            return false;

        var readings = new MapFlagRepair(assets).GetReadings(game.AbsentPeople, game.DisabledChains);
        return readings.Contains(Reading.TooFar) && !readings.Contains(Reading.Right);
    }

    List<Reading> GetReadings(IEnumerable<(int Map, int Number)> people, IEnumerable<(int Map, int Number)> chains) =>
        people.Select(x => Decide(_people, x)).Concat(chains.Select(x => Decide(_chains, x))).Distinct().ToList();

    internal string Apply(SavedGame game)
    {
        game.IsFlagPlaceKnown = true;
        var people = game.AbsentPeople.ToList();
        var chains = game.DisabledChains.ToList();
        var readings = GetReadings(people, chains);

        bool isRight = readings.Contains(Reading.Right), isTooFar = readings.Contains(Reading.TooFar);
        if (isRight && !isTooFar)
            return null; // From the original

        var whole = isRight ? Reading.Unknown : Reading.TooFar;
        int moved = 0, cleared = 0;
        game.SetMapFlags(
            Sort(_people, people, whole, ref moved, ref cleared),
            Sort(_chains, chains, whole, ref moved, ref cleared));

        return $"This saved game is from an older version: {moved} flags of people and events were one map too far"
               + (cleared > 0 ? $", {cleared} that may belong to either of two maps were cleared" : "");
    }

    List<(int Map, int Number)> Sort(FlagRules rules, List<(int Map, int Number)> flags, Reading whole, ref int moved, ref int cleared)
    {
        // Whatever belongs to the same map has probably been written by the same program
        var maps = flags.GroupBy(x => x.Map).ToDictionary(g => g.Key, g =>
        {
            var known = g.Select(x => Decide(rules, x)).Where(x => x != Reading.Unknown).Distinct().ToList();
            return known.Count == 1 ? known[0] : Reading.Unknown;
        });

        var result = new List<(int, int)>();
        foreach (var flag in flags)
        {
            var reading = whole != Reading.Unknown ? whole : Decide(rules, flag);
            if (reading == Reading.Unknown)
                reading = maps[flag.Map];

            switch (reading)
            {
                case Reading.Right:
                    result.Add(flag);
                    break;
                case Reading.TooFar:
                    if (flag.Map > 1)
                        result.Add((flag.Map - 1, flag.Number));
                    moved++;
                    break;
                default:
                    cleared++;
                    break;
            }
        }

        return result;
    }

    Reading Decide(FlagRules rules, (int Map, int Number) flag)
    {
        bool isRight = IsPossible(rules, flag) || rules.OnlyInOriginal.Contains(flag);
        bool isTooFar = IsPossible(rules, (flag.Map - 1, flag.Number));
        return isRight == isTooFar ? Reading.Unknown : isRight ? Reading.Right : Reading.TooFar;
    }

    bool IsPossible(FlagRules rules, (int Map, int Number) flag)
        => rules.Known.Contains(flag) || rules.OnSomeMap.Contains(flag.Number) && _maps.ContainsKey(flag.Map);

    internal MapFlagRepair(IAssetManager assets)
    {
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x).ToList())
            if (assets.LoadMap(id) is BaseMapData map)
                _maps[id.Id] = map;

        foreach (var (id, map) in _maps)
        {
            AddEvents(assets, map, id);
            for (int i = 0; i < map.Npcs.Count; i++)
                if (map.Npcs[i] is { Id.IsNone: false } npc && (npc.Type == NpcType.Monster || npc.Id.Type == AssetType.MonsterGroup))
                    _people.Known.Add((id, i));

            // Whoever joins the party is away from his place, without any event that says so
            for (int i = 0; i < map.Npcs.Count; i++)
                if (map.Npcs[i] is { Id.IsNone: false, Type: NpcType.Party })
                    _people.OnlyInOriginal.Add((id, i));

            // What belongs to a chest that has nothing left is switched off
            foreach (var node in map.Events.Where(x => x.Event is ChestEvent))
                _chains.OnlyInOriginal.Add((id, map.GetChainForEvent(node.Id)));
        }

        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet).Select(x => (EventSetId)x).ToList())
            if (assets.LoadEventSet(id) is { } set)
                AddEvents(assets, set, null);

        AddCopies(_people);
        AddCopies(_chains);
    }

    /// <summary>
    /// When the inside of the Former Building changes for good, the original wants to give the flags of the old map (122) to the new one
    /// (164). But it forgets that they begin with map 1, so what it copies are those of the next maps, 123 to 165. What nobody can
    /// switch off on map 165 can be off there all the same, as soon as somebody has emptied chests in the cellar of the hunters.
    /// </summary>
    void AddCopies(FlagRules rules)
    {
        foreach (var (from, to) in _copies)
            foreach (var number in rules.Known.Concat(rules.OnlyInOriginal).Where(x => x.Map == from + 1).Select(x => x.Number).Concat(rules.OnSomeMap).ToList())
                rules.OnlyInOriginal.Add((to + 1, number));
    }

    void AddEvents(IAssetManager assets, IEventSet set, int? map)
    {
        foreach (var node in set.Events)
        {
            AddEvent(node.Event, map);
            if (node.Event is DoScriptEvent script)
                foreach (var e in assets.LoadScript(script.ScriptId) ?? [])
                    AddEvent(e, map);
        }
    }

    void AddEvent(Api.Eventing.IEvent e, int? map)
    {
        void add(FlagRules rules, MapId id, int number)
        {
            if ((id.IsNone ? map : id.Id) is { } known)
                rules.Known.Add((known, number));
            else
                rules.OnSomeMap.Add(number);
        }

        switch (e)
        {
            case CloneAutomapEvent copy: _copies.Add((copy.From.Id, copy.To.Id)); break;
            case RemovePartyMemberEvent leaving when HomeNpcIndex.TryDecode(leaving.Unk6, out var home, out var slot):
                _people.OnlyInOriginal.Add((home.Id, slot)); // Where he was while he was with the party
                break;
            case ModifyNpcOffEvent { Operation: not SwitchOperation.Clear } off: add(_people, off.Map, off.NpcNum); break;
            case NpcOffEvent off: add(_people, MapId.None, off.NpcNum); break;
            case EventChainOffEvent { Operation: not SwitchOperation.Clear } off: add(_chains, off.Map, off.ChainNumber); break;
        }
    }
}
