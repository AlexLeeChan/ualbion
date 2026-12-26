using System;
using System.Linq;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.State;

/// <summary>
/// Levers, doors and people change what happens on a field. The original saves the number of the event that comes first there; until December 26, 2026 we
/// saved the number of the chain. The mark in the file says who has written it. Without one it is the original, unless a number isn't the beginning of
/// any chain.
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
            .Where(x => x.ChangeType == IconChangeType.Chain)
            .Select(x => (Change: x, Map: assets.LoadMap(x.MapId) as BaseMapData))
            .Where(x => x.Map != null)
            .ToList();

        static bool isFirstNode(BaseMapData map, ushort value) => value == UAlbion.Api.Eventing.EventNode.UnusedEventId || map.Chains.Contains(value);
        bool isOriginal = game.Mark == 0 && changes.All(x => isFirstNode(x.Map, x.Change.Value));
        if (game.Mark == 2)
            game.Mark = FirstMark;

        if (isOriginal)
            return null;

        int count = 0;
        foreach (var (change, map) in changes)
        {
            // Somebody may have gone on with a game of ours in the original. What can't be a chain is from there
            if (change.Value >= map.Chains.Count && isFirstNode(map, change.Value))
                continue;

            change.Value = map.GetFirstNode(change.Value);
            count++;
        }

        return count > 0 ? $"This saved game is from an older version: {count} changed fields got the number of their first event" : null;
    }
}
