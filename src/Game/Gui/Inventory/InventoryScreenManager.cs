using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Inventory;

public class InventoryScreenManager : Component
{
    AlbionTaskCore<bool> _source;
    EventContext _context; // What opened the chest or the door
    bool _isLocked;
    bool _wasUnlocked; // This time
    bool _lockIsTrapped; // the current chest/door has a false-branch (trap) chain — RE docs/re/RE_CHEST_TRAP.md
    IEvent _modeEvent = new InventoryOpenEvent(PartyMemberId.None); // Should never be null.
    InventoryPage _page;
    PartyMemberId _activeCharacter;
    InventoryScreen _screen;

    public InventoryScreenManager()
    {
        OnQueryAsync<ChestEvent, bool>(OpenChest);
        OnQueryAsync<DoorEvent, bool>(OpenDoor);
        OnAsync<MerchantEvent>(TalkToMerchant);
        OnAsync<DistributeItemsEvent>(Distribute);
        OnAsync<ShowBattleLootEvent>(async e =>
        {
            Raise(new SetCombatLootEvent(BuildLoot(e)));
            await Distribute(e);
            Raise(new SetCombatLootEvent(null)); // Lost for good
        });
        On<InventoryOpenEvent>(e => SetDisplayedPartyMember(e.PartyMemberId));
        On<InventorySetPageEvent>(e => _page = e.Page);
        On<InventoryOpenPositionEvent>(e =>
        {
            var party = Resolve<IParty>();
            if (party?.StatusBarOrder.Count > e.Position)
                SetDisplayedPartyMember(party.StatusBarOrder[e.Position].Id);
        });
        OnAsync<InventoryCloseEvent>(_ => Close());
        On<SessionEndingEvent>(_ =>
        {
            _modeEvent = new InventoryOpenEvent(PartyMemberId.None);
            _screen?.Remove();
            _screen = null;
            _source = null;
            _context = null;
        });
        OnAsync<LockOpenedEvent>(_ => LockOpened());
        OnAsync<LockPickFailedEvent>(_ => OnLockPickFailed());
        On<InventoryChangedEvent>(_ => LeaveWhenNothingIsLeft());
        On<TakeAllEvent>(_ =>
        {
            if (_modeEvent is ChestEvent chest)
                Raise(new InventoryTakeAllEvent(new InventoryId(chest.ChestId)));
            else if (_modeEvent is ILeftBehindEvent e)
                Raise(new InventoryTakeAllEvent(e.Source));
        });
    }

    AlbionTask TalkToMerchant(MerchantEvent e)
    {
        _source?.SetResult(false);
        _source = new AlbionTaskCore<bool>("InventoryScreenManager.TalkToMerchant");
        SetMode(e);
        if (e.GreetingText is { } text)
            Raise(new ShowMessageEvent(Resolve<ITextFormatter>().Format(text)));
        return _source.Task.AsUntyped;
    }

    // Nobody should have to look for what he has to take
    Formats.Assets.Inv.Inventory BuildLoot(ShowBattleLootEvent e)
    {
        const int mostOfIt = ItemSlot.Unlimited - 1;
        var loot = new Formats.Assets.Inv.Inventory(InventoryId.CombatLoot);
        loot.Gold.Set(AssetId.Gold, (ushort)System.Math.Min(e.Gold, mostOfIt));
        loot.Rations.Set(AssetId.Rations, (ushort)System.Math.Min(e.Rations, mostOfIt));
        int i = 0;
        foreach (var slot in e.Items.OrderBy(x => IsVital(x) ? 0 : 1).Take(Formats.Assets.Inv.Inventory.LootSlotCount))
            loot.GetSlot(Formats.Assets.Inv.Inventory.LootSlot(i++)).Set(slot.Item, slot.Amount, slot.Flags, slot.Charges, slot.Enchantment);
        return loot;
    }

    AlbionTask Distribute<T>(T e) where T : GameEvent, ILeftBehindEvent
    {
        if (LeftBehind(e).IsEmpty)
            return AlbionTask.CompletedTask;

        _source?.SetResult(false);
        _source = new AlbionTaskCore<bool>("InventoryScreenManager.Distribute");
        SetMode(e);
        return _source.Task.AsUntyped;
    }

    IInventory LeftBehind(ILeftBehindEvent e) => Resolve<IGameState>().GetInventory(e.Source);

    bool IsVital(IReadOnlyItemSlot x) => x.Item.Type == AssetType.Item && (Resolve<IAssetManager>().LoadItem(x.Item).Flags & ItemFlags.PlotItem) != 0;

    // What the party leaves behind stays with whoever left, or is lost after a fight. Nothing important may get lost that way.
    async AlbionTask Close()
    {
        if (TryResolve<IDialogManager>()?.HasDialogs == true || TryResolve<IConversationManager>()?.HasText == true) // First things first
        {
            Raise(new DismissMessageEvent());
            return;
        }

        var mode = _modeEvent;
        await RaiseA(new InventoryReturnItemInHandEvent());
        if (_modeEvent != mode)
            return;

        if (TryResolve<IInventoryManager>() is { } trade && !trade.ItemInHand.Item.IsNone)
        {
            Describe(Base.SystemText.MapPopup_NoSpaceLeft); // Otherwise nobody would understand why the screen stays
            return;
        }

        if (_modeEvent is ILeftBehindEvent e)
        {
            var inventory = LeftBehind(e);
            if (inventory.EnumerateAll().Any(IsVital))
            {
                await RaiseA(new ShowMessageEvent(Base.SystemText.Combat_YouveLeftAVitalItem));
                return;
            }

            if (!inventory.IsEmpty && !await RaiseQueryA(new YesNoPromptEvent(Base.SystemText.Combat_DoYouWantToLeaveTheRestOfTheItems)))
                return;

            if (_modeEvent != mode) // Another game was loaded, or it was closed twice
                return;
        }

        InventoryClosed(false, false);
    }

    // The lock was opened, or the trap has gone off
    async AlbionTask CloseAtOnce(bool triggeredTrap, bool unlocked)
    {
        var mode = _modeEvent;
        await RaiseA(new InventoryReturnItemInHandEvent());
        if (_modeEvent == mode)
            InventoryClosed(triggeredTrap, unlocked);
    }

    // Whoever has opened a door or a chest once never has to do it again. Whether that was so is the result for the chain that asked (Do_Door)
    AlbionTask<bool> OpenDoor(DoorEvent e)
    {
        if (e.PickDifficulty != 0 && !(HasFlag(e.DoorId) && Resolve<IGameState>().IsDoorOpen(e.DoorId)))
            return Open(e, true);

        if (Context is EventContext context)
            context.LastEventResult = true;
        return AlbionTask.FromResult(true);
    }

    AlbionTask<bool> OpenChest(ChestEvent e) =>
        Open(e, !e.IsJunkPile && e.PickDifficulty != 0 && !(HasFlag(e.ChestId) && Resolve<IGameState>().IsChestOpen(e.ChestId)));

    // 65535 is for doors that nobody remembers
    static bool HasFlag(AssetId id) => !id.IsNone && id.Id != ushort.MaxValue;

    AlbionTask<bool> Open(ILockedInventoryEvent e, bool isLocked)
    {
        _source?.SetResult(false);
        _source = new AlbionTaskCore<bool>("InventoryScreenManager.Open");
        _context = Context as EventContext;
        _isLocked = isLocked;
        _wasUnlocked = false;
        _lockIsTrapped = CurrentLockIsTrapped();
        Raise(new PushSceneEvent(SceneId.Inventory));
        SetMode(e);
        Say(isLocked ? e.OpenedText : GetTextOfOpenOne(e));
        return _source.Task;
    }

    // Fault of the original: the chests that never were locked have their text in the wrong place, so nobody ever saw it
    byte GetTextOfOpenOne(ILockedInventoryEvent e) =>
        e is ChestEvent { PickDifficulty: 0, UnlockedText: 255, OpenedText: not 255 } && !ReadVar(V.User.Debug.OriginalFaults)
        && _context?.EventSet is { } set && Resolve<IAssetManager>().IsStringDefined(new UAlbion.Formats.Assets.StringId(set.StringSetId, e.OpenedText), null)
            ? e.OpenedText
            : e.UnlockedText;

    // The texts belong to the map, as the event does
    AlbionTask Say(byte text)
    {
        if (text == 255)
            return AlbionTask.CompletedTask;

        var old = Context;
        Context = _context ?? old;
        var task = RaiseA(new TextEvent(text, TextLocation.NoPortrait, SheetId.None));
        Context = old;
        return task;
    }

    void Describe(TextId text) => Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format(text)));

    // A chest/door is "trapped" iff its event node has a false branch — the per-chest trap chain
    // (RE'd docs/re/RE_CHEST_TRAP.md: there is no trap byte; the NextIfFalse link IS the arm signal). The
    // chain interpreter parks this node on the context while the open query is awaited, so it's
    // readable here. Returning false from the query (triggeredTrap) routes the chain down that
    // false branch, exactly as the original fires the trap.
    static bool CurrentLockIsTrapped() =>
        (Context as EventContext)?.Node is IBranchNode branch && branch.NextIfFalse != null;

    // A failed SKILL pick (LockPickFailedEvent): trapped locks roll the leader's Dexterity to evade
    // (PercentRoll(Dex,100), fcn at door.c 0x5ab33); a failed evade springs the trap = close with
    // triggeredTrap so the event chain takes the false (trap) branch. Untrapped locks no-op here →
    // unlimited free retries. The key/Lockpick-item path never reaches this (it bypasses the trap).
    // A trap goes off only once: whoever has jumped aside can go on without danger.
    AlbionTask OnLockPickFailed()
    {
        if (!_isLocked)
            return AlbionTask.CompletedTask;

        if (!_lockIsTrapped)
        {
            Describe(Base.SystemText.Lock_LeaderCannotPickThisLock);
            return AlbionTask.CompletedTask;
        }

        _lockIsTrapped = false;

        var leader = Resolve<IParty>().Leader;
        int dex = leader?.Effective?.Attributes?.Dexterity?.Current ?? 0;
        int roll = Resolve<UAlbion.Game.IRandom>().Generate(100);
        if (UAlbion.Game.Combat.DamageCalculator.PercentRoll(dex, roll))
        {
            Describe(Base.SystemText.Lock_LeaderTriggeredATrapButManagedToEvadeIt);
            return AlbionTask.CompletedTask;
        }

        Describe(Base.SystemText.Lock_LeaderTriggeredATrap);
        return CloseAtOnce(triggeredTrap: true, unlocked: false); // springs the trap (false branch)
    }

    void SetMode(IEvent e)
    {
        _modeEvent = e;
        SetDisplayedPartyMember(null);
    }

    void SetDisplayedPartyMember(PartyMemberId? member)
    {
        if (Resolve<ISceneManager>().ActiveSceneId != SceneId.Inventory)
        {
            Raise(new PushSceneEvent(SceneId.Inventory));
            Raise(new SetClearColourEvent(0, 0, 0, 1));
        }

        var party = Resolve<IParty>();
        member ??= party.Leader.Id;
        if (party.WalkOrder.All(x => x.Id != member.Value))
            member = party.Leader.Id;

        _activeCharacter = member.Value;

        Raise(new SetContextEvent(ContextType.Inventory, member.Value));
        Rebuild();
    }

    void Rebuild()
    {
        _screen?.Remove();
        var scene = Resolve<ISceneManager>().GetScene(SceneId.Inventory);
        _screen = new InventoryScreen(_modeEvent, _activeCharacter, () => _page, _isLocked, _modeEvent is ILeftBehindEvent e ? LeftBehind(e) : null);
        scene.Add(_screen);
    }

    // With a key, a lockpick or without. A door is left at once, into a chest one can look now
    async AlbionTask LockOpened()
    {
        if (!_isLocked || _modeEvent is not ILockedInventoryEvent mode)
            return;

        (_isLocked, _wasUnlocked) = (false, true);
        if (mode is ChestEvent chest)
        {
            if (HasFlag(chest.ChestId))
                Raise(new SetChestOpenEvent(SwitchOperation.Set, chest.ChestId));

            await RaiseA(new InventoryReturnItemInHandEvent());
            if (_modeEvent != mode)
                return;

            Rebuild();
            await Say(chest.UnlockedText);
            return;
        }

        if (mode is DoorEvent door && HasFlag(door.DoorId))
            Raise(new SetDoorOpenEvent(SwitchOperation.Set, door.DoorId));

        await Say(mode.UnlockedText);
        if (_modeEvent == mode)
            await CloseAtOnce(false, true);
    }

    // Nothing is left of it, neither in the pile nor in the hand
    void LeaveWhenNothingIsLeft()
    {
        if (_modeEvent is ILeftBehindEvent e)
        {
            if (LeftBehind(e) is { IsEmpty: true } && TryResolve<IInventoryManager>()?.ItemInHand.Item.IsNone != false)
                InventoryClosed(false, false);
            return;
        }

        if (_modeEvent is not ChestEvent { IsJunkPile: true } pile
            || Resolve<IGameState>().GetInventory(new InventoryId(pile.ChestId)) is not { IsEmpty: true }
            || TryResolve<IInventoryManager>() is { } trade && !trade.ItemInHand.Item.IsNone)
            return;

        if ((pile.Flags & ChestFlags.Repeats) == 0 && _context is { EventSet: { Id.Type: AssetType.Map } map })
            Raise(new EventChainOffEvent(SwitchOperation.Set, (byte)map.GetChainForEvent(_context.EntryPoint), map.Id));

        InventoryClosed(false, true);
    }

    void InventoryClosed(bool triggeredTrap, bool unlocked)
    {
        _modeEvent = new InventoryOpenEvent(PartyMemberId.None);
        _screen?.Remove();
        _screen = null;
        Raise(new InventoryClosedEvent());
        Raise(new PopSceneEvent());

        var source = _source;
        _source = null;
        if (_context != null)
            _context.LastEventResult = unlocked || _wasUnlocked;
        (_context, _isLocked, _wasUnlocked) = (null, false, false);
        // triggeredTrap=false → query returns true → chain takes the Next branch (normal). A sprung
        // trap returns false → the chain takes NextIfFalse (the trap chain). RE docs/re/RE_CHEST_TRAP.md.
        source?.SetResult(!triggeredTrap);
    }
}
