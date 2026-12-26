using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Chests, things that lie around, and doors, with the events of the original maps (Do_Chest, Do_Door)</summary>
[Collection(GameDataCollection.Name)]
public class LockTests
{
    readonly HeadlessGame _game = new(true);
    AlbionTask _visit;
    bool _trapped;

    class TrapListener : Component { public TrapListener(Action action) => On<TrapEvent>(_ => action()); }
    public LockTests() => _game.Exchange.Attach(new TrapListener(() => _trapped = true));

    IMap Map => _game.Exchange.Resolve<IMapManager>().Current;
    IInventoryManager Trade => _game.Exchange.Resolve<IInventoryManager>();
    Inventory Tom => ((CharacterSheet)_game.State.GetSheet(Base.PartySheet.Tom)).Inventory;
    bool IsOpen => _game.Scene == SceneId.Inventory;
    bool Has<T>() => ConversationPlayer.Descendants((Component)_game.Exchange.Resolve<ISceneManager>().GetScene(SceneId.Inventory)).OfType<T>().Any();
    void Raise(IEvent e) => _game.Exchange.Raise(e, null);
    string Text(TextId id) => string.Concat(_game.Exchange.Resolve<ITextFormatter>().Format(id).GetBlocks().Select(x => x.Text));

    void GoTo(Base.Map map, int x, int y)
    {
        Raise(new NewGameEvent(map, (ushort)x, (ushort)y));
        _game.Run(1);
        _game.Observer.Texts.Clear();
    }

    /// <summary>Let the chain of the map happen that has this event</summary>
    ushort Visit(Predicate<MapEvent> which)
    {
        var node = Map.MapData.Events.First(x => x.Event is MapEvent e && which(e));
        _visit = _game.Exchange.RaiseA(new TriggerChainEvent(Map.MapData, node.Id, new EventSource(Map.MapId, TriggerType.Examine)), null);
        _game.Run(0.5f);
        return Map.MapData.GetChainForEvent(node.Id);
    }

    void Continue()
    {
        Raise(new DismissMessageEvent());
        _game.Run(0.5f);
    }

    sealed class FixedRandom(int number) : ServiceComponent<IRandom>, IRandom { public int Generate(int max) => number % max; }

    /// <summary>Skill 40 at a lock of 50 is a chance of 20 in a hundred: the numbers 0 to 19 open it, 20 doesn't</summary>
    [GameDataTheory]
    [InlineData(0, true)]
    [InlineData(19, true)]
    [InlineData(20, false)]
    [InlineData(21, false)]
    public void PickingHasTheChanceOfTheSkillTest(int number, bool isOpened)
    {
        var game = new HeadlessGame(true, new FixedRandom(number));
        game.Do("new_game Map.HunterClan 60 60");
        ((CharacterSheet)game.State.GetSheet(Base.PartySheet.Tom)).Skills.LockPicking.Current = 40;
        game.Exchange.Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Tom)), null);
        var pane = new InventoryLockPane(new ChestEvent(Base.Chest.HClan_StabRope, ItemId.None, 50, 255, 255));
        game.Exchange.Attach(pane);
        var results = new List<bool>();
        game.Exchange.Attach(new AdHocComponent("results", x => { x.On<LockOpenedEvent>(_ => results.Add(true)); x.On<LockPickFailedEvent>(_ => results.Add(false)); }));
        game.Exchange.Raise(new PickLockEvent(), null);
        Assert.Equal([isOpened], results);
    }

    [GameDataFact]
    public void DataKnowsJunkAndKeysTest()
    {
        var locks = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map)
            .Select(x => _game.Assets.LoadMap(x)).OfType<BaseMapData>()
            .SelectMany(x => x.Events).Select(x => x.Event).OfType<ILockedInventoryEvent>().ToList();

        Assert.Equal(143, locks.Count(x => x is ChestEvent { IsJunkPile: true }));
        Assert.DoesNotContain(locks, x => x is ChestEvent { IsJunkPile: true } && !x.Key.IsNone);
        Assert.All(locks.Where(x => !x.Key.IsNone), x => Assert.NotNull(_game.Assets.LoadItem(x.Key))); // Every key exists
    }

    [GameDataFact]
    public void JunkPileDisappearsWhenItIsEmptyTest()
    {
        GoTo(Base.Map.FlightToAlbion, 20, 20);
        ChestId id = Base.Chest.TorontoBegin_2LP;
        var pile = (Inventory)_game.State.GetInventory(new InventoryId(id));
        Assert.Equal(2, pile.BackpackSlots.Count(x => !x.Item.IsNone) == 1 ? pile.BackpackSlots.Sum(x => x.Amount) : 2);
        Tom.Slots[0].Set(Base.Item.Torch, 1);

        var chain = Visit(x => x is ChestEvent c && c.ChestId == id);
        Continue();
        Assert.True(IsOpen && Has<InventoryChestPane>());

        // Nobody can put anything there
        Raise(new InventoryPickupEvent(1, new InventoryId((PartyMemberId)Base.PartyMember.Tom), (ItemSlotId)0));
        var slot = ConversationPlayer.Descendants((Component)_game.Exchange.Resolve<ISceneManager>().GetScene(SceneId.Inventory)).OfType<LogicalInventorySlot>().First(x => x.IsJunkPile);
        Assert.True(slot.IsRefusingItems);
        Raise(new InventoryReturnItemInHandEvent());
        Assert.False(slot.IsRefusingItems);

        Raise(new InventoryTakeAllEvent(new InventoryId(id)));
        _game.Run(1);
        Assert.False(IsOpen);
        Assert.True(_visit.IsCompleted);
        Assert.True(pile.IsEmpty);
        Assert.True(_game.State.IsChainDisabled(Map.MapId, chain));
    }

    /// <summary>The last thing is in the hand: it could still go back, and nobody knows yet where it goes</summary>
    [GameDataFact]
    public void JunkPileWaitsForTheHandTest()
    {
        GoTo(Base.Map.FlightToAlbion, 20, 20);
        ChestId id = Base.Chest.TorontoBegin_LP;
        var pile = (Inventory)_game.State.GetInventory(new InventoryId(id));
        var last = pile.BackpackSlots.Single(x => !x.Item.IsNone);
        var item = last.Item;
        Assert.Equal((1, 0, 0), (last.Amount, pile.Gold.Amount, pile.Rations.Amount));
        Tom.Slots[0].Clear();
        int before = Tom.EnumerateAll().Where(x => x.Item == item).Sum(x => x.Amount);
        var chain = Visit(x => x is ChestEvent c && c.ChestId == id);
        Continue();

        Raise(new InventoryPickupEvent(1, new InventoryId(id), last.Id.Slot));
        _game.Run(1);
        Assert.Equal(item, Trade.ItemInHand.Item);
        Assert.True(pile.IsEmpty);
        Assert.True(IsOpen);
        Assert.False(_game.State.IsChainDisabled(Map.MapId, chain));

        Raise(new InventorySwapEvent(new InventoryId((PartyMemberId)Base.PartyMember.Tom), (ItemSlotId)0));
        _game.Run(1);
        Assert.False(IsOpen);
        Assert.True(_game.State.IsChainDisabled(Map.MapId, chain));
        Assert.Equal(before + 1, Tom.EnumerateAll().Where(x => x.Item == item).Sum(x => x.Amount));
    }

    /// <summary>Whoever has opened the lock and then leaves has opened the chest. A chest in the caves of the Device Maker asks for it</summary>
    [GameDataFact]
    public void OpenedChestIsASuccessTest()
    {
        foreach (bool isOpened in new[] { true, false })
        {
            GoTo(Base.Map.DjiKasGuild, 60, 60);
            var chest = new BranchNode(0, new ChestEvent(Base.Chest.DjiKas_TH_3GH, default, 30, 255, 255));
            var success = new EventNode(2, new TextEvent(1, TextLocation.NoPortrait, SheetId.None));
            var result = new BranchNode(1, new QueryPreviousActionResultEvent(QueryOperation.NonZero, 0, 0)) { Next = success };
            chest.Next = result;
            var set = new TestEventSet(Map.MapId.ToMapText(), chest, result, success);
            _ = _game.Exchange.RaiseA(new TriggerChainEvent(set, 0, new EventSource(Map.MapId, TriggerType.Normal)), null);
            _game.Run(0.5f);
            Assert.True(Has<InventoryLockPane>());
            if (isOpened)
                Raise(new LockOpenedEvent());
            _game.Run(0.5f);
            Raise(new InventoryCloseEvent());
            _game.Run(0.5f);
            Assert.False(IsOpen);
            Assert.Equal(isOpened, _game.Observer.Texts.Any(x => x.StartsWith("text 1", StringComparison.Ordinal)));
            Continue();
        }
    }

    [GameDataFact]
    public void JunkPileStaysWhileSomethingIsLeftTest()
    {
        GoTo(Base.Map.FlightToAlbion, 20, 20);
        var chain = Visit(x => x is ChestEvent c && c.ChestId == (ChestId)Base.Chest.TorontoBegin_2LP);
        Continue();
        Raise(new InventoryCloseEvent());
        _game.Run(1);
        Assert.False(IsOpen);
        Assert.False(_game.State.IsChainDisabled(Map.MapId, chain));
    }

    /// <summary>The text is opened together with the screen, and may not disappear behind it</summary>
    [GameDataFact]
    public void TextLiesAboveTheChestTest()
    {
        GoTo(Base.Map.HunterClan, 24, 64);
        Visit(x => x is ChestEvent { PickDifficulty: 0, OpenedText: 210 });
        var collect = new CollectDialogsEvent();
        Raise(collect);
        var screen = collect.Dialogs.OfType<InventoryScreen>().Single();
        var text = collect.Dialogs.OfType<UAlbion.Game.Gui.Dialogs.TextDialog>().Single();
        Assert.True(text.Depth > screen.Depth);
    }

    [GameDataFact]
    public void TextOfAnOpenChestTest()
    {
        foreach (bool isOriginal in new[] { false, true })
        {
            GoTo(Base.Map.HunterClan, 24, 64);
            _game.Do($"set User.Debug.OriginalFaults {isOriginal}");
            Visit(x => x is ChestEvent { PickDifficulty: 0, OpenedText: 210 });
            Assert.Equal(isOriginal ? 0 : 1, _game.Observer.Texts.Count(x => x.StartsWith("text 210", StringComparison.Ordinal)));
            Assert.True(Has<InventoryChestPane>());
            Continue();
            Raise(new InventoryCloseEvent());
            _game.Run(1);
        }

        _game.Do("set User.Debug.OriginalFaults false");
    }

    [GameDataFact]
    public void UnlockedChestStaysOpenTest()
    {
        GoTo(Base.Map.DjiKasGuild, 60, 60);
        ChestId id = Base.Chest.DjiKas_TH_3GH;
        bool IsIt(MapEvent x) => x is ChestEvent c && c.ChestId == id;
        Visit(IsIt);
        Assert.True(Has<InventoryLockPane>());
        Assert.False(_game.State.IsChestOpen(id));

        Raise(new LockOpenedEvent());
        _game.Run(0.5f);
        Assert.True(IsOpen && Has<InventoryChestPane>() && !Has<InventoryLockPane>());
        Assert.True(_game.State.IsChestOpen(id));
        Raise(new InventoryCloseEvent());
        _game.Run(1);
        Assert.False(IsOpen);

        Visit(IsIt);
        Assert.True(Has<InventoryChestPane>());
    }

    [GameDataFact]
    public void OpenDoorsDontAskAgainTest()
    {
        GoTo(Base.Map.HunterClan, 24, 64);
        DoorId id = Base.Door.HClanCellar_HunterClanKey;
        bool IsIt(MapEvent x) => x is DoorEvent d && d.DoorId == id;
        Visit(IsIt);
        Assert.Contains(_game.Observer.Texts, x => x.StartsWith("text 208", StringComparison.Ordinal));
        Continue();
        Raise(new LockOpenedEvent());
        _game.Run(0.5f);
        Assert.Contains(_game.Observer.Texts, x => x.StartsWith("text 209", StringComparison.Ordinal));
        Continue();
        Assert.False(IsOpen);
        Assert.True(_game.State.IsDoorOpen(id));

        // Now the chain goes on without a word
        GoTo(Base.Map.HunterClan, 24, 64);
        Raise(new SetDoorOpenEvent(SwitchOperation.Set, id));
        Visit(IsIt);
        Assert.False(IsOpen);
        Assert.Empty(_game.Observer.Texts);
        Assert.True(_visit.IsCompleted);
        Assert.NotEmpty(_game.State.PermanentMapChanges); // The trapdoor is open now
    }

    /// <summary>Whoever is quick avoids the trap, and then it is gone. The others get what the false branch does</summary>
    [GameDataFact]
    public void TrapGoesOffOnceTest()
    {
        foreach (bool isQuick in new[] { true, false })
        {
            GoTo(Base.Map.DjiKasGuild, 60, 60);
            var sheet = (CharacterSheet)_game.State.GetSheet(Base.PartySheet.Tom);
            sheet.Attributes.Dexterity.Current = (ushort)(isQuick ? 100 : 0);
            sheet.Attributes.Dexterity.Max = 100;
            Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Tom)));

            _trapped = false;
            Visit(x => x is ChestEvent c && c.ChestId == (ChestId)Base.Chest.DjiKas_TH_3GH);
            Raise(new LockPickFailedEvent());
            _game.Run(0.5f);
            Assert.Contains(Text(isQuick ? Base.SystemText.Lock_LeaderTriggeredATrapButManagedToEvadeIt : Base.SystemText.Lock_LeaderTriggeredATrap)[^12..], string.Join("|", _game.Observer.Texts), StringComparison.Ordinal);
            Assert.Equal(isQuick, IsOpen);
            Assert.Equal(!isQuick, _trapped);
            if (!isQuick)
                continue;

            _game.Observer.Texts.Clear();
            sheet.Attributes.Dexterity.Current = 0;
            Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Tom)));
            Raise(new LockPickFailedEvent());
            _game.Run(0.5f);
            Assert.True(IsOpen);
            Assert.Contains(Text(Base.SystemText.Lock_LeaderCannotPickThisLock)[^12..], string.Join("|", _game.Observer.Texts), StringComparison.Ordinal);
            Raise(new InventoryCloseEvent());
            _game.Run(1);
        }
    }
}
