using System;
using System.IO;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// What the events of maps and conversations do with their numbers, compared one by one with the original (EVENTS.C, QUERMOD.C, ICCHANGE.C). Here are those
/// that were different and are used.
/// </summary>
[Collection(GameDataCollection.Name)]
public class OpcodeTests
{
    static HeadlessGame NewGame(Base.Map map = Base.Map.TorontoBegin, bool isComplete = false, params string[] others)
    {
        var game = new HeadlessGame(isComplete);
        game.Do(new NewGameEvent(map, 31, 76));
        foreach (var name in others)
            game.Do("add_party_member PartyMember." + name);
        return game;
    }

    /// <summary>Runs an event in a chain of the map</summary>
    /// <returns>The answer to a question, or what "result" says afterwards</returns>
    static bool Run(HeadlessGame game, IEvent e)
    {
        const Base.Switch answer = Base.Switch.Switch123;
        game.Do(new SwitchEvent(SwitchOperation.Clear, answer, 0));
        var set = new EventNode(2, new SwitchEvent(SwitchOperation.Set, answer, 0));
        EventNode question = new BranchNode(1, (IBranchingEvent)Event.Parse("result", out _)) { Next = set };
        EventNode first = e is QueryEvent ? new BranchNode(0, (IBranchingEvent)e) { Next = set } : new EventNode(0, e) { Next = question };
        var map = Map(game).MapId;
        game.Do(new TriggerChainEvent(new TestEventSet(map.ToMapText(), first, question, set), 0, new EventSource(map, TriggerType.Normal, 20, 20)));
        return game.State.GetSwitch(answer);
    }

    static IMap Map(HeadlessGame game) => game.Exchange.Resolve<IMapManager>().Current;
    static bool Run(HeadlessGame game, string e) => Run(game, (IEvent)Event.Parse(e, out _));

    // ------------------------------------------------------------------ change_icon

    /// <summary>What is done again counts as the last, and the two layers of a block don't replace each other (Check_for_double_permanent_modification)</summary>
    [Fact]
    public void TheListOfChanges()
    {
        var list = new MapChangeCollection();
        void Add(IconChangeType type, ushort value, ChangeIconLayers layers = ChangeIconLayers.Underlay | ChangeIconLayers.Overlay, int map = 1) => list.Update(new MapId(map), 5, 6, type, layers, value);
        string All() => string.Join(" ", list.Select(x => x.Value));

        Add(IconChangeType.BlockHard, 663, ChangeIconLayers.Underlay);
        Add(IconChangeType.BlockHard, 174, ChangeIconLayers.Overlay);
        Add(IconChangeType.Overlay, 7);
        Assert.Equal("663 174 7", All());
        Add(IconChangeType.BlockHard, 664, ChangeIconLayers.Underlay); // A plate goes down, and up again
        Assert.Equal("174 7 664", All());
        Add(IconChangeType.BlockHard, 1, ChangeIconLayers.Underlay, 2);
        Assert.Equal("174 7 664 1", All());
    }

    /// <summary>
    /// Whoever takes a thing from a table changes the upper layer to 0: nothing is there, and the table below is seen. 0 became 65535, and the graphics card
    /// drew the first picture of the tileset there, in the houses of the Iskai two green leaves on the table. The original takes 0 and 1 for the same.
    /// </summary>
    [GameDataFact]
    public void ATableWithNothingOnIt()
    {
        var game = NewGame();
        var data = (MapData2D)game.Exchange.Resolve<IAssetManager>().LoadMap(Base.Map.HunterClan);
        MapChangeCollection list = [];
        list.Update(data.Id, 71, 36, IconChangeType.Overlay, 0, 0);
        list.Update(data.Id, 70, 36, IconChangeType.Overlay, 0, 1);
        list.Update(data.Id, 70, 37, IconChangeType.Underlay, 0, 0);
        list.Update(data.Id, 71, 37, IconChangeType.Underlay, 0, 0x1000 + 944);
        var map = new LogicalMap2D(game.Exchange.Resolve<IAssetManager>(), data, [], list);
        var table = map.GetUnderlay(71, 36);
        Assert.NotNull(map.GetOverlay(71, 36));

        game.Exchange.Attach(map);

        MapTile at(int x, int y) => map.RawTiles[map.Index(x, y)];
        Assert.Equal((0, 0, 0, 943), (at(71, 36).Overlay, at(70, 36).Overlay, at(70, 37).Underlay, at(71, 37).Underlay));
        Assert.Null(map.GetOverlay(71, 36));
        Assert.Same(table, map.GetUnderlay(71, 36));
    }

    /// <summary>
    /// The number of the first event stands in the file, not that of the chain. The original has written 23 for this very field of Drinno when somebody
    /// walked around it: chain 4 begins there
    /// </summary>
    [GameDataFact]
    public void AnotherChainOnAField()
    {
        var game = NewGame();
        var data = (MapData2D)game.Assets.LoadMap(Base.Map.Drinno2D);
        var map = new LogicalMapProbe(game, data);
        Assert.Equal(23, data.GetFirstNode(4));
        map.Modify(56, 43, IconChangeType.Chain, false, default, 4);
        Assert.Equal(23, game.State.PermanentMapChanges.Single().Value);
        Assert.Equal((4, 23), (data.GetZone(56, 43).Chain, data.GetZone(56, 43).Node.Id));

        map.Modify(56, 43, IconChangeType.Chain, false, default, 30000); // Nothing any more
        Assert.Equal(EventNode.UnusedEventId, game.State.PermanentMapChanges.Single().Value);
        Assert.Null(data.GetZone(56, 43).Node);
    }

    sealed class LogicalMapProbe : UAlbion.Game.Entities.Map2D.LogicalMap2D
    {
        public LogicalMapProbe(HeadlessGame game, MapData2D data) : base(game.Assets, data, game.State.TemporaryMapChanges, game.State.PermanentMapChanges) => game.Exchange.Attach(this);
    }

    [GameDataTheory]
    [InlineData(2, new[] { 4, 5, 30000 }, new[] { 23, 30, 65535 }, 3)] // Ours, until December 26, 2026
    [InlineData(1, new[] { 4, 5, 30000 }, new[] { 23, 30, 65535 }, 1)] // Its spells have to be repaired as well
    [InlineData(2, new[] { 4, 9999, 0 }, new[] { 23, 65535, 0 }, 3)]
    [InlineData(3, new[] { 4, 23 }, new[] { 4, 23 }, 3)] // New
    [InlineData(0, new[] { 23, 30, 65535 }, new[] { 23, 30, 65535 }, 0)] // The original
    [InlineData(0, new[] { 4, 5, 30000 }, new[] { 4, 5, 30000 }, 0)] // Nobody knows, see SaveFormatTests
    public void OldSavedGames(int mark, int[] before, int[] after, int newMark)
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var save = new SavedGame { Mark = mark };
        for (int i = 0; i < before.Length; i++)
            save.PermanentMapChanges.Update(Base.Map.Drinno2D, 50, (byte)i, IconChangeType.Chain, default, (ushort)before[i]);
        save.PermanentMapChanges.Update(Base.Map.Drinno2D, 50, 0, IconChangeType.Overlay, default, 4); // Other changes have other numbers
        ChainChangeRepair.Repair(save, assets);
        Assert.Equal(after.Append(4), save.PermanentMapChanges.Select(x => (int)x.Value));
        Assert.Equal(newMark, save.Mark);
        ChainChangeRepair.Repair(save, assets);
        if (mark != 1)
            Assert.Equal(after.Append(4), save.PermanentMapChanges.Select(x => (int)x.Value));
    }

    /// <summary>
    /// The same from the file to the file, together with a knife on a tail that nobody can see (HiddenTailRepair). Loading what comes out must not change
    /// anything again
    /// </summary>
    [GameDataTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OldSavedGamesAreLoaded(int mark)
    {
        var game = NewGame();
        game.State.PermanentMapChanges.Update(Base.Map.Drinno2D, 50, 1, IconChangeType.Chain, default, 4);
        Inventory Tom() => ((CharacterSheet)game.State.GetSheet(Base.PartySheet.Tom)).Inventory;
        int free = Tom().BackpackSlots.TakeWhile(x => !x.Item.IsNone).Count();
        Tom().GetSlot(ItemSlotId.Tail).Set(Base.Item.BradirsStiletto, 1, ItemSlotFlags.Broken);
        PartyRulesTests.WithSavedGame(game, () =>
        {
            var path = game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{PartyRulesTests.SaveSlot}");
            var file = File.ReadAllBytes(path);
            int at = file.AsSpan().IndexOf("AlbionHD 3"u8);
            Assert.True(at > 0);
            if (mark == 0)
                file.AsSpan(at, 10).Clear();
            else
                file[at + 9] = (byte)('0' + mark);
            File.WriteAllBytes(path, file);

            for (int i = 0; i < 3; i++)
            {
                game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
                game.Exchange.FlushQueuedEvents();
                var knife = Assert.Single(Tom().EnumerateAll(), x => x.Item == Base.Item.BradirsStiletto);
                Assert.Equal(((ItemSlotId)free, 1, ItemSlotFlags.Broken), (knife.Id.Slot, (int)knife.Amount, knife.Flags));
                Assert.Equal(mark == 0 ? 4 : 23, game.State.PermanentMapChanges.Single(x => x.ChangeType == IconChangeType.Chain && x.MapId == Base.Map.Drinno2D).Value);
                game.Do($"save_game {PartyRulesTests.SaveSlot} test");
            }
        });
    }

    // ------------------------------------------------------------------ questions

    /// <summary>Number 255 is the party, e.g. in the deserts of Umajo, and in the mine, where somebody leads it. Who isn't there is nowhere</summary>
    [GameDataFact]
    public void WhereSomebodyIsAndWhereHeLooks()
    {
        var game = NewGame(Base.Map.MineEntrance, true);
        var (x, y) = Map(game).PartyPosition;
        Assert.True(Run(game, $"is_npc_x Equals 255 {x}"));
        Assert.True(Run(game, $"is_npc_y LessThan 255 {y + 1}"));
        Assert.False(Run(game, $"is_npc_x Equals 255 {x + 1}"));

        const int number = 2;
        var person = (NpcState)game.State.Npcs[number];
        person.Id = (AssetId)(SheetId)Base.NpcSheet.Christine;
        (person.X, person.Y, person.FacingDirection) = (17, 30, Direction.South);
        foreach (var (question, answer) in new[] { ("is_npc_x Equals 2 17", true), ("is_npc_y GreaterThan 2 28", true), ("query_unkc Equals 2 2", true), ("query_unkc Equals 2 0", false) })
            Assert.Equal(answer, Run(game, question));

        person.FacingDirection = Direction.North;
        Assert.True(Run(game, "query_unkc Equals 2 0"));
        Assert.Equal(Map(game).PartyDirection == Direction.East, Run(game, "query_unkc Equals 255 1"));

        game.Do(new ModifyNpcOffEvent(SwitchOperation.Set, number, MapId.None));
        foreach (var question in new[] { "is_npc_x Equals 2 17", "is_npc_y GreaterThan 2 28", "query_unkc Equals 2 0" })
            Assert.False(Run(game, question));
    }

    /// <summary>Both ask whether somebody or something has been switched off, whatever they are called. On this plate of Kenget nothing happened before</summary>
    [GameDataFact]
    public void WhoIsGoneAndWhichChainIsOff()
    {
        var game = NewGame(Base.Map.Kenget, true);
        game.Do(new ModifyNpcOffEvent(SwitchOperation.Set, 1, MapId.None));
        Assert.True(Run(game, "is_npc_active_on_map NonZero 1 None"));
        Assert.True(Run(game, "is_npc_active_on_map NonZero 1 Map.Kenget"));
        Assert.False(Run(game, "is_npc_active_on_map NonZero 40 None"));

        Assert.False(Run(game, "is_chain_active 33 None NonZero"));
        game.Do("chain_off Set 33");
        Assert.True(Run(game, "is_chain_active 33 None NonZero"));

        const ushort plate = 27;
        var data = (MapData3D)game.Assets.LoadMap(Base.Map.Kenget);
        game.Do(new TriggerChainEvent(data, data.Chains[plate], new EventSource(data.Id, TriggerType.Normal, 20, 17)));
        Assert.False(game.State.IsNpcDisabled(MapId.None, 1));
    }

    // ------------------------------------------------------------------ texts

    /// <summary>Kind 1 is for those who can see something. It is a window, not a line in the status bar</summary>
    [GameDataTheory]
    [InlineData("text 4 NoPortrait")]
    [InlineData("text 4 1")]
    [InlineData("text 4 Visible")]
    public void ATextInAWindow(string text)
    {
        var game = NewGame(Base.Map.KounosCave, true);
        _ = game.Exchange.RaiseA(new TriggerChainEvent(new TestEventSet(((MapId)Base.Map.KounosCave).ToMapText(), new EventNode(0, (IEvent)Event.Parse(text, out _))), 0, new EventSource((MapId)Base.Map.KounosCave, TriggerType.Normal, 20, 20)), null);
        Assert.Empty(game.Observer.Errors);
        Assert.True(game.Exchange.Resolve<IConversationManager>().HasText);
    }

    // ------------------------------------------------------------------ money, food and things

    static int[] Gold(HeadlessGame game) => game.Party.StatusBarOrder.Select(x => (int)x.Effective.Inventory.Gold.Amount).ToArray();
    static int[] Food(HeadlessGame game) => game.Party.StatusBarOrder.Select(x => (int)x.Effective.Inventory.Rations.Amount).ToArray();
    static void Set(HeadlessGame game, string property, params int[] amounts)
    {
        for (int i = 0; i < amounts.Length; i++)
            game.Do($"change {game.Party.StatusBarOrder[i].Id} {property} SetAmount {amounts[i]}");
    }

    /// <summary>Whoever can't pay all of it pays nothing, and the chain is told so. Otherwise all pay the same (Is_modify_possible, Set_party_gold)</summary>
    [GameDataFact]
    public void PayingAndFinding()
    {
        var game = NewGame(others: ["Drirr"]);
        Set(game, "Gold", 100, 60);
        Assert.False(Run(game, "modify_gold SubtractAmount 400"));
        Assert.Equal([100, 60], Gold(game));
        Assert.True(Run(game, "modify_gold SubtractAmount 40"));
        Assert.Equal([80, 40], Gold(game));
        Assert.True(Run(game, "modify_gold AddAmount 10"));
        Assert.Equal([85, 45], Gold(game));
        Assert.True(Run(game, "modify_gold SetToMinimum 0"));
        Assert.Equal([0, 0], Gold(game));

        Set(game, "Food", 0, 0);
        Assert.True(Run(game, "modify_rations AddAmount 4 3"));
        Assert.Equal(4, Food(game).Sum());

        Assert.True(Run(game, new SimpleChestEvent(100, AssetId.Gold))); // In a dungeon
        Assert.Equal([50, 50], Gold(game));
        Assert.True(Run(game, new SimpleChestEvent(2, AssetId.Rations)));
        Assert.Equal(6, Food(game).Sum());
    }

    [GameDataFact]
    public void ThingsAreAllOrNothing()
    {
        var game = NewGame(others: ["Drirr"]);
        int Fruit() => game.Party.GetItemCount(Base.Item.Fruit);
        game.Do("change_item PartyMember.Tom Item.Fruit AddAmount 2");
        game.Do("change_item PartyMember.Drirr Item.Fruit AddAmount 2");
        Assert.False(Run(game, "modify_item_count SubtractAmount 5 Item.Fruit"));
        Assert.Equal(4, Fruit());
        Assert.True(Run(game, "modify_item_count SubtractAmount 3 Item.Fruit"));
        Assert.Equal(1, Fruit());
        Assert.True(Run(game, "modify_item_count SetToMinimum 0 Item.Fruit"));
        Assert.Equal(0, Fruit());
        Assert.True(Run(game, "modify_item_count SetToMinimum 0 Item.Fruit")); // There is none, and that is what was wanted
    }

    // ------------------------------------------------------------------ the floor that spins

    /// <summary>Two times round, on to another direction, the longer way, and the chain waits for it</summary>
    [GameDataTheory]
    [InlineData(4, null)]
    [InlineData(1, Direction.East)]
    [InlineData(3, Direction.West)]
    public void TheFloorSpins(byte kind, Direction? goal)
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.Jirinaar 45 44");
        game.Do("party_turn North");
        game.Run(0.1f);
        PerspectiveCamera Camera() => (PerspectiveCamera)game.Exchange.Resolve<ICameraProvider>().Camera;
        Direction Look() => Facing.FromLookDirection(Camera().LookDirection);
        Assert.Equal(Direction.North, Look());

        var map = Map(game).MapId;
        var task = game.Exchange.RaiseA(new TriggerChainEvent(new TestEventSet(map.ToMapText(), new EventNode(0, new SpinnerEvent(kind))), 0, new EventSource(map, TriggerType.Normal, 10, 10)), null);
        float turned = 0, seconds = 0, last = Yaw();
        float Yaw() => Camera().Yaw;
        while (!task.IsCompleted && seconds < 10)
        {
            game.Run(0.01f);
            seconds += 1 / 30.0f;
            turned += MathF.Abs(MathF.IEEERemainder(Yaw() - last, MathF.Tau));
            last = Yaw();
        }

        Assert.Empty(game.Observer.Errors);
        Assert.True(task.IsCompleted, $"{seconds} {turned}");
        Assert.True(Look() != Direction.North, $"{seconds} s, {turned}, {Yaw()}");
        if (goal is { } direction)
            Assert.Equal(direction, Look());
        Assert.InRange(turned / MathF.Tau, 2.49f, 2.76f);
        Assert.InRange(seconds, 1.8f, 2.6f); // 16 pictures for each time round, 20 per second

        game.Run(1);
        Assert.Equal(last, Yaw(), 0.001f);
    }
}
