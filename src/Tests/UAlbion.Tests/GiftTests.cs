using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// What the story gives always arrives, also in a full backpack. No chain of the data that gives something important asks whether it did, so the
/// story would go on without it.
/// </summary>
[Collection(GameDataCollection.Name)]
public class GiftTests(ITestOutputHelper output)
{
    static Inventory Bag(HeadlessGame game, Base.PartySheet who) => ((CharacterSheet)game.State.GetSheet(who)).Inventory;
    static InventoryId Id(Base.PartyMember who) => new((PartyMemberId)who);
    static int Count(Inventory bag, ItemId item) => bag.EnumerateAll().Where(x => x.Item == item).Sum(x => x.Amount);
    static bool IsVital(HeadlessGame game, ItemId item) => (game.Assets.LoadItem(item).Flags & ItemFlags.PlotItem) != 0;

    static HeadlessGame Play(params string[] others)
    {
        var game = new HeadlessGame(true);
        game.Exchange.Raise(new NewGameEvent(Base.Map.TorontoBegin, 33, 77), null);
        game.Run(0.5f);
        foreach (var name in others)
            game.Do("add_party_member PartyMember." + name);
        game.Observer.Seen.Clear();
        return game;
    }

    static void Fill(HeadlessGame game, Base.PartyMember who, Base.PartySheet sheet, Action<ItemSlot, int> put)
    {
        foreach (var (slot, i) in Bag(game, sheet).BackpackSlots.Select((x, i) => (x, i)))
        {
            slot.Clear();
            put(slot, i);
        }

        game.Exchange.Raise(new InventoryChangedEvent(Id(who)), null);
    }

    static void FillTom(HeadlessGame game, Action<ItemSlot, int> put) => Fill(game, Base.PartyMember.Tom, Base.PartySheet.Tom, put);
    static List<string> Told(HeadlessGame game) => game.Observer.Seen.OfType<ShowMessageEvent>().Where(x => x.Text != null)
        .Select(x => string.Concat(x.Text.GetBlocks().Select(b => b.Text))).ToList();

    static string NameOf(HeadlessGame game, ItemId item) => game.Assets.LoadStringSafe(game.Assets.LoadItem(item).Name);

    /// <summary>The four chains that hand over what the story can't go on without, played with 24 things in the backpack</summary>
    [GameDataFact]
    public void FullBackpacksGetWhatTheStoryNeedsTest()
    {
        HeadlessGame.LoadAssets();
        foreach (var (id, node, gifts) in new (AssetId, int, ItemId[])[]
        {
            ((MapId)Base.Map.CantosHouse, 61, [Base.Item.TheSeed, Base.Item.StorageMedium, Base.Item.JoesChip]),
            ((MapId)Base.Map.CantosHouse, 15, [Base.Item.DjiCantosStone]),
            ((EventSetId)Base.EventSet.SebaiLiWrinn, 38, [Base.Item.HunterClanKey]),
            ((EventSetId)Base.EventSet.Tharnos, 31, [Base.Item.TharnossPermit])
        })
        {
            foreach (bool hasFriend in new[] { false, true })
            {
                var game = hasFriend ? Play("Drirr") : Play();
                FillTom(game, (x, _) => x.Set(Base.Item.Sword, 1));
                Fill(game, Base.PartyMember.Drirr, Base.PartySheet.Drirr, (_, _) => { });
                IEventSet set = id.Type == AssetType.Map ? (IEventSet)game.Assets.LoadMap((MapId)id) : game.Assets.LoadEventSet((EventSetId)id);
                _ = game.Exchange.RaiseA(new TriggerChainEvent(set, (ushort)node, new EventSource(id, TriggerType.Action)) { IgnoreDisabled = true }, null);
                for (int i = 0; i < 25; i++)
                {
                    game.Run(0.3f);
                    game.Exchange.Raise(new DismissMessageEvent(), null);
                }

                var tom = Bag(game, Base.PartySheet.Tom);
                Assert.All(gifts, x => Assert.Equal(1, Count(tom, x)));
                Assert.Equal(24 - gifts.Length, Count(tom, Base.Item.Sword));
                Assert.Equal(hasFriend ? gifts.Length : 0, Count(Bag(game, Base.PartySheet.Drirr), Base.Item.Sword));
                Assert.Equal(gifts.Length, Told(game).Count(x => x.Contains(NameOf(game, Base.Item.Sword), StringComparison.Ordinal) && x.Contains("Drirr", StringComparison.Ordinal) == hasFriend));
            }
        }
    }

    /// <summary>
    /// Every event of the data that gives a thing: 47 to one person, 19 to the party. (The ten that change a used tool are in ThingsTests.) Whatever
    /// is in the backpack, the gift arrives, and everything else is still there or the player was told where it went.
    /// </summary>
    [GameDataFact]
    public void EveryGiftOfTheDataArrivesTest()
    {
        var game = Play();
        var gifts = Enumerate(game.Assets).Select(x => x.Event).Where(x => x is ChangeItemEvent { Operation: NumericOperation.AddAmount } or ModifyItemCountEvent { Operation: NumericOperation.AddAmount }).ToList();
        Assert.Equal((47, 19), (gifts.Count(x => x is ChangeItemEvent), gifts.Count(x => x is ModifyItemCountEvent)));
        ItemId Of(IEvent e) => e is ChangeItemEvent c ? c.ItemId : ((ModifyItemCountEvent)e).ItemId;
        int AmountOf(IEvent e) => e is ChangeItemEvent c ? c.Amount : ((ModifyItemCountEvent)e).Amount;

        var different = gifts.DistinctBy(x => x.ToString()).ToList();
        var vital = different.Where(x => IsVital(game, Of(x))).Select(x => Of(x).ToString()).Distinct().Order().ToList();
        output.WriteLine($"{different.Count} different ones, {vital.Count} important things: {string.Join(", ", vital)}");
        Assert.Equal((27, 14), (different.Count, vital.Count));

        var things = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Item).Select(x => game.Assets.LoadItem(x)).Where(x => x is { Value: > 0 }).ToList();
        var random = new Random(7);
        foreach (var e in different)
        {
            for (int n = 0; n < 5; n++)
            {
                FillTom(game, (x, _) =>
                {
                    var thing = things[random.Next(things.Count)];
                    x.Set(thing.Id, (ushort)(thing.IsStackable ? random.Next(1, 100) : 1));
                });
                game.Observer.Seen.Clear();
                var tom = Bag(game, Base.PartySheet.Tom);
                var before = tom.BackpackSlots.GroupBy(x => x.Item).ToDictionary(x => x.Key, x => x.Sum(y => y.Amount));
                before[Of(e)] = before.GetValueOrDefault(Of(e)) + AmountOf(e);
                game.Do(e);

                var after = tom.BackpackSlots.Where(x => !x.Item.IsNone).GroupBy(x => x.Item).ToDictionary(x => x.Key, x => x.Sum(y => y.Amount));
                Assert.Equal(before[Of(e)], after.GetValueOrDefault(Of(e)));
                var told = string.Join(" ", Told(game));
                foreach (var (item, amount) in before)
                {
                    int lost = amount - after.GetValueOrDefault(item);
                    Assert.True(lost == 0 || told.Contains(lost > 1 ? $"{lost} x {NameOf(game, item)}" : NameOf(game, item), StringComparison.Ordinal), $"{e}: {lost} of {item} vanished. {told}");
                }
            }
        }
    }

    static IEnumerable<(IEventNode Node, IEvent Event)> Enumerate(IAssetManager assets)
    {
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x).ToList())
            foreach (var x in assets.LoadMap(id) is BaseMapData map ? map.Events : [])
                yield return (x, x.Event);
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet).ToList())
            foreach (var x in assets.LoadEventSet(id)?.Events ?? [])
                yield return (x, x.Event);
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Script).ToList())
            foreach (var x in assets.LoadScript(id) ?? [])
                yield return (null, x);
    }

    /// <summary>For a thing on a map nobody has to give anything away, it stays where it is, if the chain asks. Nine don't: there room is made</summary>
    [GameDataFact]
    public void ThingsOnMapsStayThereTest()
    {
        var game = Play();
        var things = Enumerate(game.Assets).Where(x => x.Event is SimpleChestEvent { ChestType: SimpleChestItemType.Item }).ToList();
        var unasked = things.Where(x => x.Node?.Next?.Event is not QueryPreviousActionResultEvent).ToList();
        output.WriteLine($"{things.Count} things on maps, {unasked.Count} without a question: {string.Join(", ", unasked.Select(x => x.Event).Distinct())}");
        Assert.Equal(9, unasked.Count);
        Assert.DoesNotContain(unasked, x => IsVital(game, ((SimpleChestEvent)x.Event).ItemId));
        foreach (var e in unasked.Select(x => (SimpleChestEvent)x.Event))
        {
            FillTom(game, (x, _) => x.Set(Base.Item.Sword, 1));
            game.Observer.Seen.Clear();
            var set = new TestEventSet(default, new EventNode(0, e));
            game.Do(new TriggerChainEvent(set, 0, new EventSource((MapId)Base.Map.TorontoBegin, TriggerType.Normal, 33, 77)));
            Assert.Equal((e.Amount, 23), (Count(Bag(game, Base.PartySheet.Tom), e.ItemId), Count(Bag(game, Base.PartySheet.Tom), Base.Item.Sword)));
            Assert.Single(Told(game));
        }

        game.Observer.Seen.Clear();

        FillTom(game, (x, _) => x.Set(Base.Item.Sword, 1));
        game.Do("simple_chest 1 Item.Lever");
        Assert.Equal((0, 24), (Count(Bag(game, Base.PartySheet.Tom), Base.Item.Lever), Count(Bag(game, Base.PartySheet.Tom), Base.Item.Sword)));
        Assert.Empty(Told(game));
    }

    /// <summary>First heaps are joined, then the cheapest heap goes, never anything important</summary>
    [GameDataFact]
    public void WhatGoesTest()
    {
        var game = Play("Drirr", "Sira");
        var tom = Bag(game, Base.PartySheet.Tom);
        var (drirr, sira) = (Bag(game, Base.PartySheet.Drirr), Bag(game, Base.PartySheet.Sira));
        void Give() => game.Do("change_item PartyMember.Tom Item.TheSeed AddAmount 1");

        FillTom(game, (x, i) => x.Set(i is 3 or 9 ? Base.Item.Torch : Base.Item.Sword, (ushort)(i is 3 or 9 ? 20 : 1)));
        Give();
        Assert.Equal((40, 22, 1), (Count(tom, Base.Item.Torch), Count(tom, Base.Item.Sword), Count(tom, Base.Item.TheSeed)));
        Assert.Empty(Told(game));

        // The cheapest heap: a dagger goes before the swords, and a thing that nobody buys is not cheap
        var (dagger, sword) = (game.Assets.LoadItem(Base.Item.Dagger), game.Assets.LoadItem(Base.Item.Sword));
        Assert.True(dagger.Value < sword.Value);
        var priceless = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Item).Select(x => game.Assets.LoadItem(x)).First(x => x is { Value: 0 } && (x.Flags & ItemFlags.PlotItem) == 0);
        FillTom(game, (x, i) => x.Set(i switch { 5 => Base.Item.Dagger, 6 => priceless.Id, _ => Base.Item.Sword }, 1));
        Fill(game, Base.PartyMember.Drirr, Base.PartySheet.Drirr, (_, _) => { });
        Give();
        Assert.Equal((0, 22, 1), (Count(tom, Base.Item.Dagger), Count(tom, Base.Item.Sword), Count(tom, priceless.Id)));
        Assert.Equal(1, Count(drirr, Base.Item.Dagger));
        game.Observer.Seen.Clear();

        // 23 important things and a sword: it goes to the first who has room
        FillTom(game, (x, i) => x.Set(i == 11 ? Base.Item.Sword : Base.Item.StrengthAmulet, 1, i == 11 ? ItemSlotFlags.Broken : 0));
        Fill(game, Base.PartyMember.Drirr, Base.PartySheet.Drirr, (x, _) => x.Set(Base.Item.Dagger, 1));
        Fill(game, Base.PartyMember.Sira, Base.PartySheet.Sira, (_, _) => { });
        Give();
        Assert.Equal((23, 1), (Count(tom, Base.Item.StrengthAmulet), Count(tom, Base.Item.TheSeed)));
        Assert.Equal(24, Count(drirr, Base.Item.Dagger));
        Assert.Equal(ItemSlotFlags.Broken, sira.BackpackSlots.Single(x => x.Item == Base.Item.Sword).Flags);
        Assert.Contains("Sira", Assert.Single(Told(game)), StringComparison.Ordinal);

        // Nothing can go: somebody else takes the gift itself
        game.Observer.Seen.Clear();
        FillTom(game, (x, _) => x.Set(Base.Item.StrengthAmulet, 1));
        Give();
        Assert.Equal((24, 1), (Count(tom, Base.Item.StrengthAmulet), Count(sira, Base.Item.TheSeed)));
        Assert.Contains("Sira", Assert.Single(Told(game)), StringComparison.Ordinal);
    }

    /// <summary>The next event of a chain waits until the player has read it</summary>
    [GameDataFact]
    public void ThePlayerHasToReadItTest()
    {
        var game = Play();
        FillTom(game, (x, _) => x.Set(Base.Item.Sword, 1));
        var task = game.Exchange.RaiseA(new ChangeItemEvent((TargetId)Base.PartyMember.Tom, Base.Item.TheSeed, NumericOperation.AddAmount, 1), null);
        game.Run(2);
        Assert.False(task.IsCompleted);
        Assert.Equal(1, Count(Bag(game, Base.PartySheet.Tom), Base.Item.TheSeed));
        game.Exchange.Raise(new DismissMessageEvent(), null);
        Assert.True(task.IsCompleted);
    }
}
