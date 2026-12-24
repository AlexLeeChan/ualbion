using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Base;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>Who is absent and which event chains are off: where the original looks for it, and what becomes of older saved games of ours</summary>
[Collection(GameDataCollection.Name)]
public class MapFlagTests(ITestOutputHelper output)
{
    const int People = 0x4172, Chains = 0x2f2, Reserve = 0xcc; // Counted from the date on

    static string SavePath(HeadlessGame game) => game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{PartyRulesTests.SaveSlot}");
    static int Header(byte[] save) => 4 + BitConverter.ToUInt16(save) + 8;
    static bool Get(byte[] save, int array, int index) => (save[Header(save) + array + index / 8] >> (index & 7) & 1) != 0;
    static void Set(byte[] save, int array, int index, bool value)
    {
        ref byte b = ref save[Header(save) + array + index / 8];
        b = (byte)(value ? b | 1 << (index & 7) : b & ~(1 << (index & 7)));
    }

    static HeadlessGame Begin()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Finish(() => game.State.CanSave, "the beginning");
        game.Observer.Errors.Clear();
        return game;
    }

    /// <summary>Seen in a game that was begun and saved in the original: persons 12 and 23 of map 300 are at 299 * 96, its chain 2 at 299 * 250</summary>
    [GameDataFact]
    public void TheOriginalFindsThem()
    {
        var game = Begin();
        game.Do("chain_off Set 2 Map.TorontoBegin");
        PartyRulesTests.WithSavedGame(game, () =>
        {
            var save = File.ReadAllBytes(SavePath(game));
            Assert.Equal([299 * 96 + 12, 299 * 96 + 23], Enumerable.Range(0, 512 * 96).Where(i => Get(save, People, i)));
            Assert.Equal([299 * 250 + 2], Enumerable.Range(0, 512 * 250).Where(i => Get(save, Chains, i)));
        });
    }

    /// <summary>
    /// A saved game as we wrote it before, and one that was continued by us after the original had saved it. Both go on as they should
    /// and are saved in the right place.
    /// </summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void OlderGamesOfOursAreConverted(bool alsoFromTheOriginal)
    {
        var game = Begin();
        game.Do("chain_off Set 2 Map.TorontoBegin");
        PartyRulesTests.WithSavedGame(game, () =>
        {
            var expected = File.ReadAllBytes(SavePath(game));
            var old = (byte[])expected.Clone();
            Array.Clear(old, Header(old) + Reserve, 200);
            foreach (var (array, index, perMap) in new[] { (People, 299 * 96 + 12, 96), (People, 299 * 96 + 23, 96), (Chains, 299 * 250 + 2, 250) })
            {
                Set(old, array, index, alsoFromTheOriginal);
                Set(old, array, index + perMap, true);
            }

            File.WriteAllBytes(SavePath(game), old);
            for (int i = 0; i < 2; i++) // Loading what comes out must not move it again
            {
                game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
                game.Exchange.FlushQueuedEvents();
                Assert.Equal([12, 23], Enumerable.Range(0, 96).Where(x => game.State.IsNpcDisabled(Map.TorontoBegin, (byte)x)));
                Assert.True(game.State.IsChainDisabled(Map.TorontoBegin, 2));
                Assert.DoesNotContain(true, Enumerable.Range(0, 96).Select(x => game.State.IsNpcDisabled(new MapId(301), (byte)x)));
                game.Do($"save_game {PartyRulesTests.SaveSlot} test");
                var save = File.ReadAllBytes(SavePath(game));
                foreach (var (array, length) in new[] { (People, 512 * 96), (Chains, 512 * 250) })
                    Assert.Equal(Enumerable.Range(0, length).Where(x => Get(expected, array, x)), Enumerable.Range(0, length).Where(x => Get(save, array, x)));
            }
        });
    }

    static SavedGame Build(IEnumerable<(int, int)> people, IEnumerable<(int, int)> chains)
    {
        var game = new SavedGame { IsFlagPlaceKnown = false };
        game.SetMapFlags(people, chains);
        return game;
    }

    static List<(int, int)> TooFar(IEnumerable<(int Map, int Number)> flags) => flags.Select(x => (x.Map + 1, x.Number)).ToList();

    // Everything that events and fights of the data can do
    static (List<(int Map, int Number)> People, List<(int Map, int Number)> Chains) FindFlags(IAssetManager assets)
    {
        var people = new HashSet<(int, int)>();
        var chains = new HashSet<(int, int)>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x).ToList())
        {
            if (assets.LoadMap(id) is not BaseMapData map)
                continue;

            for (int i = 0; i < map.Npcs.Count; i++)
                if (map.Npcs[i] is { Type: NpcType.Monster, Id.IsNone: false })
                    people.Add((id.Id, i));

            foreach (var e in map.Events.Select(x => x.Event))
            {
                if (e is ModifyNpcOffEvent { Operation: SwitchOperation.Set } npc)
                    people.Add((npc.Map.IsNone ? id.Id : npc.Map.Id, npc.NpcNum));
                if (e is EventChainOffEvent { Operation: SwitchOperation.Set } chain)
                    chains.Add((chain.Map.IsNone ? id.Id : chain.Map.Id, chain.ChainNumber));
            }
        }

        return (people.ToList(), chains.ToList());
    }

    /// <summary>
    /// Every single thing that can happen in a game, after the beginning that all games have in common: both kinds of saved games are recognised,
    /// and nobody is absent who isn't in the other kind.
    /// </summary>
    [GameDataFact]
    public void BothKindsAreRecognised()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var repair = new MapFlagRepair(assets);
        var (people, chains) = FindFlags(assets);
        (int, int)[] start = [(300, 12), (300, 23)];
        foreach (var flag in people)
        {
            var all = start.Append(flag).Distinct().Order().ToList();
            var original = Build(all, []);
            repair.Apply(original);
            Assert.Equal(all, original.AbsentPeople);

            var ours = Build(TooFar(all), []);
            repair.Apply(ours);
            Assert.Equal(all, ours.AbsentPeople);
            Assert.True(ours.IsFlagPlaceKnown);
        }

        foreach (var flag in chains)
        {
            var original = Build(start, [flag]);
            repair.Apply(original);
            Assert.Equal([flag], original.DisabledChains);
            var ours = Build(TooFar(start), TooFar([flag]));
            repair.Apply(ours);
            Assert.Equal([flag], ours.DisabledChains);
        }

        Assert.True(people.Count > 900 && chains.Count > 200, $"{people.Count} people, {chains.Count} chains");
    }

    /// <summary>
    /// Whole games of the original, late in the story: many are absent, chests are empty, and in the Former Building the flags of the
    /// hunters' cellar have been copied to a map where nobody can set them. Most of these games were once taken for
    /// mixed ones, and people who had gone came back.
    /// </summary>
    [GameDataFact]
    public void LateGamesOfTheOriginalStayAsTheyAre()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var repair = new MapFlagRepair(assets);
        var (people, chains) = FindFlags(assets);
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x).ToList())
        {
            if (assets.LoadMap(id) is not BaseMapData map)
                continue;

            chains.AddRange(map.Events.Where(x => x.Event is ChestEvent).Select(x => (id.Id, (int)map.GetChainForEvent(x.Id))));
            people.AddRange(Enumerable.Range(0, map.Npcs.Count).Where(i => map.Npcs[i] is { Id.IsNone: false, Type: NpcType.Party }).Select(i => (id.Id, i)));
        }

        var random = new Random(6);
        int copied = 0, absentCopies = 0;
        for (int n = 0; n < 200; n++)
        {
            double share = 0.1 + 0.8 * random.NextDouble();
            var absent = people.Where(_ => random.NextDouble() < share).Append((300, 12)).Append((300, 23)).Distinct().Order().ToList();
            var off = chains.Where(x => x.Map != 165 && random.NextDouble() < share).Append((300, 2)).Distinct().ToList();
            var copies = off.Where(x => x.Item1 == 123).Select(x => (165, x.Item2)).ToList();
            var copiedPeople = absent.Where(x => x.Item1 == 123).Select(x => (165, x.Item2)).ToList(); // Seen in DOSBox: people as well
            absent = absent.Where(x => x.Item1 != 165).Concat(copiedPeople).Distinct().Order().ToList();
            copied += copies.Count;
            absentCopies += copiedPeople.Count;
            off = off.Concat(copies).Distinct().Order().ToList();
            var game = Build(absent, off);
            repair.Apply(game);
            Assert.Equal(absent, game.AbsentPeople);
            Assert.Equal(off, game.DisabledChains);
        }

        Assert.True(copied > 200 && absentCopies > 200, $"{copied} chains, {absentCopies} people");
    }

    /// <summary>
    /// Begun in the original and continued by us. Only what could be either is cleared, so a beaten monster may be back. But nobody is
    /// missing, and no event either, that would be there in one of the two readings.
    /// </summary>
    [GameDataFact]
    public void NobodyIsLostWhenItCannotBeDecided()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var repair = new MapFlagRepair(assets);
        var (people, _) = FindFlags(assets);
        (int, int)[] start = [(300, 12), (300, 23)];
        int cleared = 0;
        foreach (var flag in people)
        {
            var before = Build(start.Concat(TooFar([flag])).Concat(TooFar(start)).Distinct(), []);
            repair.Apply(before);
            Assert.Empty(before.AbsentPeople.Except(start.Append(flag)));
            cleared += before.AbsentPeople.Contains(flag) ? 0 : 1;
        }

        output.WriteLine($"{people.Count} people, {cleared} of them would be back");
        Assert.InRange(cleared, 1, people.Count * 6 / 10);

        // Later on only the chain is left of the beginning. Without it it's a game of ours that somebody began elsewhere, for a test
        var both = people.First(x => people.Contains((x.Map + 1, x.Number)));
        var original = Build([both], [(300, 2)]);
        repair.Apply(original);
        Assert.Equal([both], original.AbsentPeople);
        foreach (var beginning in new (int, int)[][] { [], [(300, 2)] })
        {
            var ours = Build(TooFar([both]), TooFar(beginning));
            repair.Apply(ours);
            Assert.Equal([both], ours.AbsentPeople);
            Assert.Equal(beginning, ours.DisabledChains);
        }
    }
}
