using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Who uses a thing on the map or in the backpack has one less of it, if it is one of those that are gone after their use</summary>
[Collection(GameDataCollection.Name)]
public class UsedThingTests
{
    static readonly string Report = Environment.GetEnvironmentVariable("USED_THINGS_REPORT"); // A file for the list of all places

    internal record Place(IEventSet Set, ushort Entry, EventSource Source, int Npc, ItemId Item, bool Vanishes, IReadOnlyList<IEventNode> Chain);

    static List<IEventNode> Walk(IEventNode start)
    {
        var seen = new List<IEventNode>();
        var open = new Stack<IEventNode>([start]);
        while (open.TryPop(out var node))
        {
            if (node == null || seen.Contains(node))
                continue;
            seen.Add(node);
            if (node is IBranchNode branch)
                open.Push(branch.NextIfFalse);
            open.Push(node.Next);
        }

        return seen;
    }

    static string Describe(IEnumerable<IEventNode> nodes) => string.Join("; ", nodes.Select(x => x.Event.ToString()));

    /// <summary>Every place of a map where a chain asks whether a certain thing was used</summary>
    internal static List<Place> FindPlaces(IAssetManager assets)
    {
        var result = new List<Place>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
        {
            if (assets.LoadMap(id) is not BaseMapData map)
                continue;

            var zones = new List<MapEventZone>();
            map.GetZonesOfType(zones, TriggerTypes.UseItem);
            var starts = zones.Where(x => x.Node != null).Select(x => (x.Node, new EventSource(map.Id, TriggerType.UseItem, x.X, x.Y), -1))
                .Concat(map.Npcs.Select((x, i) => (Npc: x, Index: i)).Where(x => x.Npc.Node != null && (x.Npc.Triggers & TriggerTypes.UseItem) != 0).Select(x => (x.Npc.Node, new EventSource(map.Id, TriggerType.UseItem), x.Index)));
            foreach (var (node, source, npc) in starts)
                foreach (var query in Walk(node).Where(x => x.Event is QueryUsedItemEvent).ToList())
                {
                    var item = ((QueryUsedItemEvent)query.Event).ItemId;
                    result.Add(new Place(map, node.Id, source, npc, item, (assets.LoadItem(item).Flags & ItemFlags.Unk4) != 0, Walk(query.Next)));
                }
        }

        return result;
    }

    /// <summary>Whatever a chain takes after it has asked for a thing is that thing. One event of the original wants 140 knives for a fruit</summary>
    [GameDataFact]
    public void TheThingThatWasUsedIsTakenTest()
    {
        var assets = new HeadlessGame().Assets;
        var wrong = new List<string>();
        int taken = 0, corrected = 0;
        foreach (var place in FindPlaces(assets))
        {
            foreach (var e in place.Chain.Select(x => x.Event).OfType<ChangeItemEvent>().Where(x => x.Operation == NumericOperation.SubtractAmount))
            {
                var right = OriginalEventFaults.Correct(e);
                taken++;
                if (right != e)
                    corrected++;
                if (right.ItemId != place.Item || right.Amount != 1 || right.Target != e.Target)
                    wrong.Add($"{place.Set.Id} {place.Source.X},{place.Source.Y}: {place.Item} is used, {right}");
            }
        }

        Assert.Empty(wrong);
        Assert.True(taken > 100, $"{taken}");
        Assert.Equal(7, corrected); // All mouths, and nothing else
    }

    /// <summary>Thrown into a mouth in the old building: the mouth goes away, and there is one less. The other fruits, a knife and the things of the others stay</summary>
    [GameDataTheory]
    [InlineData(5, false)]
    [InlineData(1, false)]
    [InlineData(5, true)]
    public void FruitForTheMouthTest(int amount, bool isOriginal)
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.OldFormerBuilding 74 21");
        game.Run(1);
        game.Do("dismiss_message");
        game.Do($"set User.Debug.OriginalFaults {(isOriginal ? "true" : "false")}");
        var tom = ((CharacterSheet)game.State.GetSheet(Base.PartySheet.Tom)).Inventory;
        foreach (var slot in tom.BackpackSlots)
            slot.Clear();
        tom.Slots[3].Set(Base.Item.Fruit, (ushort)amount);
        tom.Slots[4].Set(Base.Item.Knife, 1);
        tom.Slots[5].Set(Base.Item.Fruit3, 2);
        var place = FindPlaces(game.Assets).First(x => x.Item == (ItemId)Base.Item.Fruit);
        var map = game.Exchange.Resolve<IMapManager>().Current;
        Assert.Equal(place.Set.Id, (AssetId)map.MapId);
        int Changes() => game.State.TemporaryMapChanges.Count;
        int before = Changes();
        _ = game.Exchange.RaiseA(new TriggerChainEvent(map.MapData, place.Entry, place.Source) { UsedItem = place.Item }, null);
        game.Run(2);
        Assert.True(Changes() > before); // The mouth has disappeared
        Assert.Contains(game.Observer.Texts, x => x.StartsWith("text 63", StringComparison.Ordinal));

        Assert.Equal(isOriginal ? amount : amount - 1, tom.EnumerateAll().Where(x => x.Item == Base.Item.Fruit).Sum(x => x.Amount));
        Assert.Equal(1, tom.EnumerateAll().Where(x => x.Item == Base.Item.Knife).Sum(x => x.Amount));
        Assert.Equal(2, tom.EnumerateAll().Where(x => x.Item == Base.Item.Fruit3).Sum(x => x.Amount));
        game.Do("set User.Debug.OriginalFaults false");
    }

    [GameDataFact]
    public void ReportTest()
    {
        if (string.IsNullOrEmpty(Report))
            return;

        var assets = new HeadlessGame().Assets;
        string Name(ItemId id) => assets.LoadItem(id) == null ? id.ToString() : $"{id} \"{assets.LoadStringSafe(assets.LoadItem(id).Name)}\"";
        var lines = new List<string> { "ON A MAP: map, square or person, thing, does it vanish, what comes then" };
        lines.AddRange(FindPlaces(assets).Select(x => string.Join('\t', x.Set.Id, x.Npc < 0 ? $"{x.Source.X},{x.Source.Y}" : $"npc {x.Npc}", Name(x.Item), x.Vanishes ? "VANISHES" : "stays", Describe(x.Chain))));
        lines.Add("QUERIES AND CHANGES ANYWHERE");
        foreach (var type in new[] { AssetType.Map, AssetType.EventSet })
            foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(type))
                foreach (var node in (type == AssetType.Map ? (assets.LoadMap(id) as BaseMapData)?.Events : assets.LoadEventSet(id)?.Events) ?? [])
                    if (node.Event is QueryUsedItemEvent or ChangeUsedItemEvent)
                        lines.Add($"{id}\t{node.Id}\t{node.Event}\t{Describe(Walk(node).Skip(1).Take(6))}");
        lines.Add("IN THE BACKPACK");
        foreach (var set in AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet).Select(x => assets.LoadEventSet(x)).Where(x => x != null))
            foreach (var node in set.Events.Where(x => x.Event is ActionEvent { ActionType: ActionType.UseItem }))
            {
                var argument = ((ActionEvent)node.Event).Argument;
                var item = argument.Type == AssetType.Item && !argument.IsNone ? assets.LoadItem(argument) : null;
                lines.Add($"{set.Id}\t{(item == null ? argument.ToString() : Name(argument))}\t{item?.TypeId}\t{(item == null ? "?" : (item.Flags & ItemFlags.Unk4) != 0 ? "VANISHES" : "stays")}\t{Describe(Walk(node.Next))}");
            }

        lines.Add("ALL THINGS THAT VANISH");
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Item))
            if (assets.LoadItem(id) is { } item && (item.Flags & ItemFlags.Unk4) != 0)
                lines.Add($"{Name(id)}\t{item.TypeId}");
        lines.Add("WHERE THINGS ARE");
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Chest).Concat(AssetMapping.Global.EnumerateAssetsOfType(AssetType.Merchant)))
            foreach (var slot in assets.LoadInventory(id)?.EnumerateAll().Where(x => x.Item.Type == AssetType.Item) ?? [])
                lines.Add($"{Name(slot.Item)}\t{slot.Amount}\t{id}");
        foreach (var type in new[] { AssetType.PartySheet, AssetType.NpcSheet, AssetType.MonsterSheet })
            foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(type))
                foreach (var slot in assets.LoadSheet(id)?.Inventory?.EnumerateAll().Where(x => x.Item.Type == AssetType.Item) ?? [])
                    lines.Add($"{Name(slot.Item)}\t{slot.Amount}\t{id}");
        File.WriteAllLines(Report, lines);
    }
}
