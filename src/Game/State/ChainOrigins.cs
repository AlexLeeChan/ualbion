using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.State;

/// <summary>
/// What the events of the game can put into the list of changed fields where they change what happens there: we wrote the number of the chain until December 26,
/// 2026, the original writes the number of its first event. For a given field the two never overlap, see SaveFormatTests, so the maps tell who has written a number.
/// </summary>
public sealed class ChainOrigins
{
    /// <summary>The numbers for one field, or for any field of a map</summary>
    public sealed class Numbers
    {
        public HashSet<ushort> Chains { get; } = [];
        public HashSet<ushort> FirstNodes { get; } = [];
    }

    readonly IAssetManager _assets;
    readonly Dictionary<MapId, (Numbers Anywhere, Dictionary<(int X, int Y), Numbers> Fields)> _maps = [];
    readonly List<ChangeIconEvent> _conversations;
    readonly HashSet<(MapId From, MapId To)> _copies = [];

    public ChainOrigins(IAssetManager assets)
    {
        _assets = assets ?? throw new ArgumentNullException(nameof(assets));

        // They change the map on which they are held, whichever that is
        _conversations = AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet)
            .Select(x => assets.LoadEventSet(x))
            .Where(x => x != null)
            .SelectMany(x => x.Events)
            .Select(x => x.Event)
            .OfType<ChangeIconEvent>()
            .Where(x => x.ChangeType == IconChangeType.Chain)
            .ToList();

        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
            if (assets.LoadMap(id) is BaseMapData map)
                foreach (var copy in map.Events.Select(x => x.Event).OfType<CloneAutomapEvent>())
                    _copies.Add((copy.From, copy.To));
    }

    /// <summary>Whether only we can have written this number there (true), only the original (false), or nobody can tell (null)</summary>
    public bool? IsOurs(MapChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var numbers = Get(change.MapId, change.X, change.Y).ToList();
        bool isChain = numbers.Any(x => x.Chains.Contains(change.Value));
        return isChain == numbers.Any(x => x.FirstNodes.Contains(change.Value)) ? null : isChain;
    }

    public IEnumerable<Numbers> Get(MapId id, int x, int y)
    {
        var (anywhere, fields) = Get(id);
        yield return anywhere;
        if (fields.TryGetValue((x, y), out var field))
            yield return field;

        // The building of the Formers gets the changes of its other map, as they are
        foreach (var (from, to) in _copies)
            if (to == id && from != id)
                foreach (var numbers in Get(from, x, y))
                    yield return numbers;
    }

    internal (Numbers Anywhere, Dictionary<(int X, int Y), Numbers> Fields) Get(MapId id)
    {
        if (_maps.TryGetValue(id, out var known))
            return known;

        var result = (Anywhere: new Numbers(), Fields: new Dictionary<(int X, int Y), Numbers>());
        _maps[id] = result;
        if (_assets.LoadMap(id) is not BaseMapData map)
            return result;

        foreach (var e in map.Events.Select(x => x.Event).OfType<ChangeIconEvent>().Where(x => x.ChangeType == IconChangeType.Chain && (x.MapId.IsNone || x.MapId == id)).Concat(_conversations))
        {
            var numbers = result.Anywhere; // Beside whoever or whatever has set it off, that can be a person who walks around
            if (e.Scope is EventScope.AbsPerm or EventScope.AbsTemp && !result.Fields.TryGetValue((e.X, e.Y), out numbers))
                result.Fields[(e.X, e.Y)] = numbers = new Numbers();

            numbers.Chains.Add(e.Value);
            numbers.FirstNodes.Add(map.GetFirstNode(e.Value));
        }

        return result;
    }
}
