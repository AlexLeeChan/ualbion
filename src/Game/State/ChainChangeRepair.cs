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
    /// <param name="game">Is changed</param>
    /// <param name="assets">The maps</param>
    /// <param name="origins">Takes a second to collect. Whoever repairs several games can do it once</param>
    public static string Repair(SavedGame game, IAssetManager assets, ChainOrigins origins = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(assets);
        if (game.Mark >= FirstMark)
            return null;

        var changes = game.PermanentMapChanges.Concat(game.TemporaryMapChanges)
            .Where(x => x.ChangeType == IconChangeType.Chain && x.Value != EventNode.UnusedEventId)
            .GroupBy(x => x.MapId)
            .Select(x => (Changes: x, Map: assets.LoadMap(x.Key) as BaseMapData))
            .Where(x => x.Map != null)
            .SelectMany(x => x.Changes, (x, change) => (Change: change, x.Map))
            .ToList();

        bool isOurs = game.Mark > 0 || changes.Count > 0 && MapFlagRepair.IsOurs(game, assets);
        if (game.Mark == FirstMark - 1)
            game.Mark = FirstMark;

        if (!isOurs || changes.Count == 0)
            return null;

        // The original keeps our mark. So a game that was begun there and saved by us, or the other way round, has numbers of both. The events of the game tell
        // for each of them who has written it. No event writes what they don't know. It is ours like the mark, unless it can be the first event of a chain in a
        // game that has something of the original
        origins ??= new ChainOrigins(assets);
        var owners = changes.Select(x => origins.IsOurs(x.Change)).ToList();
        static bool isFirstNode(BaseMapData map, ushort value) => map.Chains.Contains(value);
        bool isMixed = owners.Contains(false) || changes.Any(x => x.Change.Value >= x.Map.Chains.Count && isFirstNode(x.Map, x.Change.Value));

        int count = 0;
        foreach (var ((change, map), isOwn) in changes.Zip(owners))
        {
            if (!(isOwn ?? !(isMixed && isFirstNode(map, change.Value))))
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
