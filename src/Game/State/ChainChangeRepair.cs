using System;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.State;

/// <summary>
/// Levers, doors and people change what happens on a field. The original saves the number of the event that comes first there; until December 26, 2026 we
/// saved the number of the chain. Only games that are ours for certain are repaired: those with an older mark, and those without one whose flags can't be
/// from the original (<see cref="MapFlagRepair"/>). All others are left alone.
/// </summary>
public static class ChainChangeRepair
{
    const int FirstMark = 3;

    /// <returns>What was done, or null if there was nothing to do. The mark is only raised where nobody else has to look at it any more</returns>
    public static string Repair(SavedGame game, IAssetManager assets)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(assets);
        if (game.Mark >= FirstMark)
            return null;

        var changes = game.PermanentMapChanges.Concat(game.TemporaryMapChanges)
            .Where(x => x.ChangeType == IconChangeType.Chain && x.Value != EventNode.UnusedEventId)
            .Select(x => (Change: x, Map: assets.LoadMap(x.MapId) as BaseMapData))
            .Where(x => x.Map != null)
            .ToList();

        bool isOurs = game.Mark > 0 || changes.Count > 0 && MapFlagRepair.IsOurs(game, assets);
        if (game.Mark == FirstMark - 1)
            game.Mark = FirstMark;

        if (!isOurs)
            return null;

        // Somebody may have gone on with a game of ours in the original, and that keeps the mark. What can't be a chain is from there, and then nobody knows
        // any more where a number is from that can be both
        static bool isChain(BaseMapData map, ushort value) => value < map.Chains.Count;
        static bool isFirstNode(BaseMapData map, ushort value) => map.Chains.Contains(value);
        bool isMixed = changes.Any(x => !isChain(x.Map, x.Change.Value) && isFirstNode(x.Map, x.Change.Value));

        int count = 0;
        foreach (var (change, map) in changes)
        {
            if (isMixed && isFirstNode(map, change.Value))
                continue;

            change.Value = map.GetFirstNode(change.Value);
            count++;
        }

        return count > 0 ? $"This saved game is from an older version: {count} changed fields got the number of their first event" : null;
    }

    /// <summary>The first event of the same chain on another map that has the same chains, but other numbers of events. If none begins there nothing happens any more</summary>
    public static ushort GetSameChain(BaseMapData from, BaseMapData to, ushort firstNode)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        int chain = firstNode == EventNode.UnusedEventId ? -1 : from.Chains.IndexOf(firstNode);
        return chain < 0 ? EventNode.UnusedEventId : to.GetFirstNode((ushort)chain);
    }
}
