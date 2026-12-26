using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Who has written a saved game, what becomes of the changed fields in it, and games that are newer than the program</summary>
[Collection(GameDataCollection.Name)]
public class SaveFormatTests
{
    static readonly MapId Drinno = Base.Map.Drinno2D, Before = Base.Map.OldFormerBuilding, Afterwards = Base.Map.OldFormerBuildingPostFight, Toronto = Base.Map.TorontoBegin;
    static string SavePath(HeadlessGame game) => game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{PartyRulesTests.SaveSlot}");

    static HeadlessGame Begin()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Finish(() => game.State.CanSave, "the beginning");
        game.Observer.Errors.Clear();
        return game;
    }

    static IAssetManager Assets => HeadlessGame.LoadAssets().Resolve<IAssetManager>();
    static void Add(MapChangeCollection list, MapId map, int place, int value) => list.Update(map, 50, (byte)place, IconChangeType.Chain, default, (ushort)value);
    static int[] Values(MapChangeCollection list) => list.Where(x => x.ChangeType == IconChangeType.Chain).Select(x => (int)x.Value).ToArray();

    // ------------------------------------------------------------------ the fight in the Former Building

    /// <summary>
    /// The building of the Formers has two maps, one for the time after the fight, with the same chains but other numbers of events. Whoever looked at
    /// a mouth that he had fed before began to talk with Argim. The original copies the numbers as they are
    /// </summary>
    [GameDataFact]
    public void ChainsKeepTheirMeaningOnTheOtherMap()
    {
        var game = new HeadlessGame();
        game.Do(new NewGameEvent(Toronto, 31, 76));
        var (old, map) = ((BaseMapData)game.Assets.LoadMap(Before), (BaseMapData)game.Assets.LoadMap(Afterwards));
        var changes = game.State.PermanentMapChanges;
        const int fed = 19;
        Assert.NotEqual(old.GetFirstNode(fed), map.GetFirstNode(fed));
        for (int i = 0; i < old.Chains.Count; i++)
            Add(changes, Before, i, old.GetFirstNode((ushort)i));
        Add(changes, Before, 200, EventNode.UnusedEventId);
        changes.Update(Before, 1, 1, IconChangeType.Wall, default, 146); // Other numbers stay

        var copy = map.Events.Concat(old.Events).Select(x => x.Event).OfType<CloneAutomapEvent>().First();
        Assert.Equal((Before, Afterwards), (copy.From, copy.To));
        game.Do(copy);
        foreach (var change in changes.Where(x => x.MapId == Afterwards && x.ChangeType == IconChangeType.Chain && x.Y != 200))
            if (old.GetFirstNode(change.Y) != EventNode.UnusedEventId)
                Assert.Equal(map.GetFirstNode(change.Y), change.Value);

        Assert.Equal(old.Chains.Count, changes.Count(x => x.MapId == Afterwards && x.ChangeType == IconChangeType.Chain && x.Y != 200));
        Assert.Equal(EventNode.UnusedEventId, changes.Single(x => x.MapId == Afterwards && x.Y == 200).Value);
        Assert.Equal(146, changes.Single(x => x.MapId == Afterwards && x.ChangeType == IconChangeType.Wall).Value);
    }

    // ------------------------------------------------------------------ whose game is it?

    /// <summary>Absent people of the Toronto, from the first moment of a game on. We put them one map too far then</summary>
    static void SetFlags(SavedGame save, bool original, bool ours)
    {
        foreach (var number in new[] { 12, 23 })
        {
            if (original) save.SetNpcDisabled(Toronto, number, true);
            if (ours) save.SetNpcDisabled(new MapId(Toronto.Id + 1), number, true);
        }
    }

    /// <summary>
    /// Nobody touches a game of the original, whatever stands in it, e.g. the numbers that it copies in the building of the Formers, or rubbish. Without a mark
    /// only those are ours whose flags can't be from the original
    /// </summary>
    [GameDataTheory]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)] // Somebody has gone on with it in the other program
    [InlineData(false, false, false)] // Nobody knows
    public void OnlyOursAreRepaired(bool original, bool ours, bool isRepaired)
    {
        var assets = Assets;
        var save = new SavedGame { Mark = 0 };
        SetFlags(save, original, ours);
        var map = (BaseMapData)assets.LoadMap(Drinno);
        int[] numbers = [4, 5, 23, 30, 65535]; // No event of this map writes 23 or 30 as the number of a chain, so those are the original's in any case
        for (int i = 0; i < numbers.Length; i++)
            Add(save.PermanentMapChanges, Drinno, i, numbers[i]);
        Add(save.PermanentMapChanges, Afterwards, 99, 146); // Copied by the original. Not the beginning of any chain there
        Add(save.TemporaryMapChanges, Drinno, 1, 4);

        ChainChangeRepair.Repair(save, assets);
        int First(int x) => map.GetFirstNode((ushort)x);
        Assert.Equal(isRepaired ? [First(4), First(5), 23, 30, 65535, 146] : [.. numbers, 146], Values(save.PermanentMapChanges));
        Assert.Equal([isRepaired ? First(4) : 4], Values(save.TemporaryMapChanges));
        Assert.Equal(0, save.Mark); // MapFlagRepair has to look at it as well
    }

    /// <summary>All of the changes that the data know, in a game of the original</summary>
    [GameDataFact]
    public void AWholeGameOfTheOriginalIsLeftAlone()
    {
        var game = Begin();
        var changes = game.State.PermanentMapChanges;
        foreach (var map in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => game.Assets.LoadMap(x)).OfType<BaseMapData>())
            foreach (var chain in map.Events.Select(x => x.Event).OfType<ChangeIconEvent>().Where(x => x.ChangeType == IconChangeType.Chain).Select(x => x.Value).Distinct())
                changes.Update(map.Id, (byte)(1 + chain / 200), (byte)(chain % 200), IconChangeType.Chain, default, map.GetFirstNode(chain));
        Add(changes, Afterwards, 201, 146);
        var before = changes.Select(x => x.ToString()).ToList();
        Assert.True(before.Count > 350, $"{before.Count}");

        PartyRulesTests.WithSavedGame(game, () =>
        {
            var file = File.ReadAllBytes(SavePath(game));
            SetMark(file, null);
            File.WriteAllBytes(SavePath(game), file);
            for (int i = 0; i < 2; i++)
            {
                game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
                game.Exchange.FlushQueuedEvents();
                Assert.Equal(before, game.State.PermanentMapChanges.Select(x => x.ToString()));
                Assert.True(game.State.IsNpcDisabled(Toronto, 12));
                game.Do($"save_game {PartyRulesTests.SaveSlot} test");
            }
        });
    }

    /// <summary>
    /// The mark says that it is ours. A number that could be both, a chain and the first event of another one, is a chain then. But if there is something that
    /// only the original can have added, nobody knows any more
    /// </summary>
    [GameDataTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void NumbersThatCouldBeBoth(int mark)
    {
        var assets = Assets;
        var (id, map) = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (Id: (MapId)x, Map: assets.LoadMap(x) as BaseMapData)).First(x => x.Map != null && Both(x.Map).Count() > 1);
        int both = Both(map).First(x => map.GetFirstNode((ushort)x) != x), only = Enumerable.Range(0, map.Chains.Count).First(x => !map.Chains.Contains((ushort)x));
        int added = map.Chains.First(x => x >= map.Chains.Count && x != EventNode.UnusedEventId);
        static IEnumerable<int> Both(BaseMapData x) => Enumerable.Range(0, x.Chains.Count).Where(y => x.Chains.Contains((ushort)y) && x.GetFirstNode((ushort)y) != y);

        SavedGame Build(params int[] numbers)
        {
            var save = new SavedGame { Mark = mark };
            for (int i = 0; i < numbers.Length; i++)
            {
                Add(save.PermanentMapChanges, id, i, numbers[i]);
                Add(save.TemporaryMapChanges, id, i, numbers[i]);
            }

            ChainChangeRepair.Repair(save, assets);
            Assert.Equal(Values(save.PermanentMapChanges), Values(save.TemporaryMapChanges));
            return save;
        }

        int First(int x) => map.GetFirstNode((ushort)x);
        Assert.Equal([First(both), First(both)], Values(Build(both, both).PermanentMapChanges));
        Assert.Equal([First(both), First(only)], Values(Build(both, only).PermanentMapChanges));
        Assert.Equal([both, First(only), added, 65535], Values(Build(both, only, added, 65535).PermanentMapChanges));
    }

    /// <summary>
    /// What the premise of <see cref="ChainOrigins"/> is: for no field of any map can a number be from both, unless it means the same. Whatever is changed beside
    /// somebody or something can be anywhere on the map, and conversations change the map on which they are held
    /// </summary>
    [GameDataFact]
    public void NoNumberCanBeFromBoth()
    {
        var assets = Assets;
        var origins = new ChainOrigins(assets);
        var both = new List<string>();
        int count = 0;
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x))
        {
            if (assets.LoadMap(id) is not BaseMapData map)
                continue;

            foreach (var (x, y) in origins.Get(id).Fields.Keys.Append((255, 255)))
            {
                var numbers = origins.Get(id, x, y).ToList();
                var chains = numbers.SelectMany(n => n.Chains).ToHashSet();
                var nodes = numbers.SelectMany(n => n.FirstNodes).ToHashSet();
                count += chains.Count + nodes.Count;
                both.AddRange(chains.Where(n => nodes.Contains(n) && map.GetFirstNode(n) != n).Select(n => $"{id} {x},{y}: {n}, chain that begins with {map.GetFirstNode(n)}"));
            }
        }

        Assert.True(both.Count == 0, $"{both.Count} of {count}: {string.Join("; ", both.Take(40))}");
        Assert.True(count > 1000, $"{count}");
    }

    /// <summary>Every change of a chain that the data know, at its field, or at a made-up one if it is made beside somebody</summary>
    static List<(MapId Map, byte X, byte Y, ushort Chain, ushort First)> AllChanges(IAssetManager assets)
    {
        var result = new List<(MapId, byte, byte, ushort, ushort)>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x))
            if (assets.LoadMap(id) is BaseMapData map)
                foreach (var e in map.Events.Select(x => x.Event).OfType<ChangeIconEvent>().Where(x => x.ChangeType == IconChangeType.Chain && x.MapId.IsNone))
                    result.Add(e.Scope is EventScope.AbsPerm or EventScope.AbsTemp
                        ? (id, (byte)e.X, (byte)e.Y, e.Value, map.GetFirstNode(e.Value))
                        : (id, (byte)201, (byte)result.Count, e.Value, map.GetFirstNode(e.Value)));
        return result.Distinct().ToList();
    }

    /// <summary>
    /// Begun in the original and saved by an older version, or begun by us and continued in the original: either way our mark is in the file, and numbers of both.
    /// The maps tell which is whose, also where there is nothing else in the list
    /// </summary>
    [GameDataTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void EveryNumberKeepsItsMeaning(int mark)
    {
        var assets = Assets;
        var all = AllChanges(assets);
        var origins = new ChainOrigins(assets);
        Assert.True(all.Count > 500, $"{all.Count}");
        int differ = all.Count(x => x.Chain != x.First);
        Assert.True(differ > 450, $"{differ}");

        List<int> Repair(IEnumerable<((MapId Map, byte X, byte Y, ushort Chain, ushort First) Change, bool IsOurs)> what, bool isTemporary)
        {
            var save = new SavedGame { Mark = mark };
            var list = isTemporary ? save.TemporaryMapChanges : save.PermanentMapChanges;
            foreach (var (x, isOurs) in what)
                list.Add(new MapChange { MapId = x.Map, X = x.X, Y = x.Y, ChangeType = IconChangeType.Chain, Value = isOurs ? x.Chain : x.First });
            ChainChangeRepair.Repair(save, assets, origins);
            return list.Select(x => (int)x.Value).ToList();
        }

        var right = all.Select(x => (int)x.First).ToList();
        foreach (bool isTemporary in new[] { false, true })
        {
            Assert.Equal(right, Repair(all.Select(x => (x, false)), isTemporary)); // Nothing of ours but the mark
            Assert.Equal(right, Repair(all.Select(x => (x, true)), isTemporary));
            Assert.Equal(right, Repair(all.Select((x, i) => (x, i % 2 == 0)), isTemporary));
            Assert.Equal(right, Repair(all.Select((x, i) => (x, i % 3 != 0)), isTemporary));
        }

        foreach (var x in all.Where(x => x.First != x.Chain).DistinctBy(x => (x.Map, x.Chain)).Where((_, i) => i % 3 == 0)) // Alone in the file
            foreach (bool isOurs in new[] { false, true })
                Assert.Equal([x.First], Repair([(x, isOurs)], false));
    }

    /// <summary>In the building of the Formers the original leaves the numbers of the other map. They are its own, whatever they do there</summary>
    [GameDataFact]
    public void NumbersThatTheOriginalHasCopied()
    {
        var assets = Assets;
        var (old, map) = ((BaseMapData)assets.LoadMap(Before), (BaseMapData)assets.LoadMap(Afterwards));
        const int fed = 19;
        var (x, y, _) = Fields(old).First(z => z.Chain == fed);
        foreach (var (number, expected) in new[] { (fed, map.GetFirstNode(fed)), (old.GetFirstNode(fed), old.GetFirstNode(fed)), (map.GetFirstNode(fed), map.GetFirstNode(fed)) })
        {
            var save = new SavedGame { Mark = 2 };
            save.PermanentMapChanges.Update(Afterwards, x, y, IconChangeType.Chain, default, (ushort)number);
            ChainChangeRepair.Repair(save, assets);
            Assert.Equal([expected], Values(save.PermanentMapChanges));
        }

        static IEnumerable<(byte X, byte Y, int Chain)> Fields(BaseMapData map) => map.Events.Select(x => x.Event).OfType<ChangeIconEvent>()
            .Where(x => x.ChangeType == IconChangeType.Chain).Select(x => x.Scope is EventScope.AbsPerm or EventScope.AbsTemp ? ((byte)x.X, (byte)x.Y, (int)x.Value) : ((byte)74, (byte)4, x.Value));
    }

    // ------------------------------------------------------------------ lists that are shorter than their place

    /// <summary>
    /// The original writes how large its piece of memory is, and how much of it is in use. We read all of it. Seen in DOSBox: 575 changes, and
    /// room for 607
    /// </summary>
    [GameDataFact]
    public void OnlyWhatIsInUseIsRead()
    {
        var game = Begin();
        for (int i = 0; i < 41; i++) Add(game.State.PermanentMapChanges, Drinno, i, 23);
        for (int i = 0; i < 43; i++) Add(game.State.TemporaryMapChanges, Toronto, i, 2);
        PartyRulesTests.WithSavedGame(game, () =>
        {
            var file = File.ReadAllBytes(SavePath(game));
            var (permanent, temporary, visited) = (game.State.PermanentMapChanges.Count, game.State.TemporaryMapChanges.Count, 0);
            var larger = file.ToList();
            foreach (var (count, size, free) in new[] { (permanent, MapChange.SizeOnDisk, 32 * MapChange.SizeOnDisk), (temporary, MapChange.SizeOnDisk, 3 * MapChange.SizeOnDisk + 1), (visited, VisitedEvent.SizeOnDisk, 5 * VisitedEvent.SizeOnDisk) })
            {
                byte[] head = [.. BitConverter.GetBytes((uint)(count * size + 2)), .. BitConverter.GetBytes((ushort)count)];
                int at = Enumerable.Range(0x7000, larger.Count - 0x7000 - head.Length).First(i => head.Select((b, j) => larger[i + j] == b).All(x => x));
                larger.InsertRange(at + 6 + count * size, Enumerable.Range(0, free).Select(x => (byte)(x * 37 + 112)));
                BitConverter.GetBytes((uint)(count * size + 2 + free)).CopyTo(head, 0);
                for (int j = 0; j < 4; j++) larger[at + j] = head[j];
            }

            File.WriteAllBytes(SavePath(game), [.. larger]);
            game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
            game.Exchange.FlushQueuedEvents();
            Assert.Empty(game.Observer.Errors);
            Assert.Equal((permanent, temporary), (game.State.PermanentMapChanges.Count, game.State.TemporaryMapChanges.Count));
            Assert.All(game.State.PermanentMapChanges, x => Assert.Equal((Drinno, 23), (x.MapId, (int)x.Value)));
            game.Do($"save_game {PartyRulesTests.SaveSlot} test");
            Assert.Equal(file.Length, File.ReadAllBytes(SavePath(game)).Length); // What comes behind it was found as well, nothing is left of the rubbish
            Assert.Equal("Tom", game.Members.Single());
        });
    }

    // ------------------------------------------------------------------ newer than the program

    static void SetMark(byte[] file, string mark)
    {
        int at = file.AsSpan().IndexOf("AlbionHD "u8);
        Assert.Equal(4 + BitConverter.ToUInt16(file) + 8 + 0xcc, at);
        file.AsSpan(at, 20).Clear();
        if (mark != null)
            System.Text.Encoding.ASCII.GetBytes("AlbionHD " + mark).CopyTo(file, at);
    }

    /// <summary>A program that doesn't know the format says so and doesn't even begin. Older ones destroyed the games of newer ones without a word</summary>
    [GameDataTheory]
    [InlineData("4", 4, true)]
    [InlineData("9", 9, false)]
    [InlineData("12", 12, true)]
    public void ANewerGameIsNotLoaded(string mark, int format, bool isPlaying)
    {
        var game = Begin();
        PartyRulesTests.WithSavedGame(game, () =>
        {
            var file = File.ReadAllBytes(SavePath(game));
            SetMark(file, mark);
            File.WriteAllBytes(SavePath(game), [.. file[..^200], .. new byte[70]]); // It may look quite different
            var player = isPlaying ? game : new HeadlessGame(true);
            if (!isPlaying)
                player.Exchange.Raise(new UAlbion.Game.Events.SetSceneEvent(UAlbion.Game.Scenes.SceneId.MainMenu), null);
            if (isPlaying)
                game.Do("change PartyMember.Tom Gold SetAmount 77");

            _ = player.Exchange.RaiseA(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
            player.Exchange.FlushQueuedEvents();
            player.Run(0.1f);
            var window = Assert.Single(player.Windows.OfType<TextDialog>());
            Assert.Contains($"{format}", string.Concat(ConversationPlayer.Descendants(window).OfType<UAlbion.Game.Gui.Text.UiTextBlock>().Select(x => x.ToString())), StringComparison.Ordinal);
            player.Do("dismiss_message");
            Assert.Empty(player.Windows.OfType<TextDialog>());
            Assert.Empty(player.Observer.Errors);
            Assert.Equal(isPlaying, player.State.Loaded);
            if (isPlaying)
                Assert.Equal(77, player.Party.Leader.Effective.Inventory.Gold.Amount);
        });
    }

    [Fact]
    public void Formats()
    {
        foreach (int format in new[] { 0, 1, 2, SavedGame.CurrentMark, 9, 10, 123 })
            Assert.Equal(format, new SavedGame { Mark = 7, UnkCC = new byte[200] }.With(format).Mark);
        var save = new SavedGame { Mark = 12 };
        save.Mark = 3; // Nothing is left of the longer one
        Assert.Equal(3, save.Mark);
        Assert.Equal(new SavedGame().UnkCC, save.UnkCC);
    }

    // ------------------------------------------------------------------ money

    /// <summary>What lies there after a fight can be more than somebody can carry. A part of it that was put back wrapped around</summary>
    [Fact]
    public void ALargePileOfMoney()
    {
        ItemSlot Pile(InventoryType type, int amount) { var x = new ItemSlot(new InventorySlotId(new InventoryId(type, 1), ItemSlotId.Gold)); x.Set(AssetId.Gold, (ushort)amount); return x; }
        var (hand, pile) = (Pile(InventoryType.Temporary, 29659), Pile(InventoryType.CombatLoot, 35005));
        pile.TransferFrom(hand, null, _ => null);
        Assert.Equal((64664, 0), (pile.Amount, hand.Amount));

        hand = Pile(InventoryType.Temporary, 29659);
        pile.TransferFrom(hand, null, _ => null);
        Assert.Equal((ushort.MaxValue - 1, 64664 + 29659 - ushort.MaxValue + 1), (pile.Amount, hand.Amount)); // The largest number means as many as one likes

        foreach (var (there, room) in new[] { (30000, 2767), (32767, 0), (40000, 0) }) // Only a mistake makes it that large
        {
            (hand, pile) = (Pile(InventoryType.Temporary, 5000), Pile(InventoryType.Player, there));
            pile.TransferFrom(hand, null, _ => null);
            Assert.Equal((there + room, 5000 - room), (pile.Amount, hand.Amount));
        }
    }
}

static class SavedGameExtensions
{
    public static SavedGame With(this SavedGame save, int mark)
    {
        save.Mark = mark;
        return save;
    }
}
