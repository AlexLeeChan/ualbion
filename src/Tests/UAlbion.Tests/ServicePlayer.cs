using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Tests;

/// <summary>Visits trainers, healers, inns and merchants with the real windows, and gives prepared answers.</summary>
class ServicePlayer : Component
{
    public HeadlessGame Game { get; }
    public ServicePlayer(params string[] members) : this(Base.Map.TorontoBegin, members) { }
    public ServicePlayer(Base.Map map, params string[] members)
    {
        Game = new HeadlessGame();
        Game.Exchange.Attach(new PlaceActionManager());
        Game.Exchange.Attach(new InventoryScreenManager());
        Game.Exchange.Attach(this);
        Game.Do(new NewGameEvent(map, 20, 20));
        foreach (var member in members)
            Game.Do("add_party_member PartyMember." + member);

        On<ShowMessageEvent>(e => Messages.Add(e.TextId.IsNone ? Letters(e.Text) : Name(e.TextId)));
        On<HoverTextEvent>(e => { if (e.Source != null) Hints.Add(Letters(e.Source)); });
        On<YesNoPromptEvent>(e => Questions.Add(e.Text == null ? e.StringId.ToString() : Read(e.Text)));
        On<NumericPromptEvent>(e => Offers.Add(e.Max));
        On<ItemQuantityPromptEvent>(e => Offers.Add(e.Max));
        On<ListPromptEvent>(e => List = e.Options);
        On<ItemPromptEvent>(e => Items = e.Options);
        On<PartyMemberPromptEvent>(e => Refused = e.Refusals.Keys.Select(x => ((AssetId)x).ToString().Split('.')[1]).ToList());
    }

    public List<string> Messages { get; } = []; // The names of system texts, or the letters of others
    public List<string> Hints { get; } = []; // Shown in the bar at the bottom
    public List<string> Questions { get; } = [];
    public List<int> Offers { get; } = []; // The largest number that could be chosen
    public IReadOnlyList<ListPromptOption> List { get; private set; } = [];
    public IReadOnlyList<ItemPromptOption> Items { get; private set; } = [];
    public List<string> Refused { get; private set; } = [];

    static string Name(TextId id) => ((AssetId)id).ToString().Split('.')[1];
    static string Read(IText text) => string.Concat(text.GetBlocks().Select(x => x.Text));
    static string Letters(IText text) => ConversationPlayer.Letters(Read(text));
    public string Text(TextId id) => Letters(Game.Exchange.Resolve<ITextFormatter>().Format(id));

    public ICharacterSheet this[string name] => Game.State.GetSheet(Enum.Parse<Base.PartySheet>(name));
    public CharacterSheet Sheet(string name) => (CharacterSheet)this[name];
    public int Gold(string name) => this[name].Inventory.Gold.Amount;
    public int Food(string name) => this[name].Inventory.Rations.Amount;
    public void SetGold(params (string Name, int Amount)[] all)
    {
        foreach (var (name, amount) in all)
            Game.Do($"change PartyMember.{name} Gold SetAmount {amount}");
    }

    public int Life(string name) => this[name].Combat.LifePoints.Current;
    public void SetLife(string name, int amount) => Game.Do($"change PartyMember.{name} Health SetAmount {amount}");
    public void Afflict(string name, PlayerCondition condition) => Game.Do($"change_status PartyMember.{name} {condition} SetToMaximum");
    public void UseOriginalFaults() => Game.Do("set User.Gameplay.OriginalFaults true");

    public void Clear()
    {
        Messages.Clear();
        Hints.Clear();
        Questions.Clear();
        Offers.Clear();
        Refused = [];
        List = [];
        Items = [];
    }

    /// <summary>
    /// Go to a service of the original data. Answers are the number of the member, the entry, or the amount, for questions
    /// 1 = yes and 2 = no, and 0 closes the window.
    /// </summary>
    /// <returns>Whether the chain regards the visit as a success</returns>
    public bool Visit(string service, StringSetId texts, params int[] answers)
    {
        var place = new EventNode(0, Event.Parse("place_action " + service, out var error) ?? throw new FormatException(error));
        var yes = new EventNode(2, new TextEvent(1, TextLocation.NoPortrait, SheetId.None));
        var result = new BranchNode(1, new QueryPreviousActionResultEvent(QueryOperation.NonZero, 0, 0)) { Next = yes };
        place.Next = result;

        Clear();
        Game.Observer.Texts.Clear();
        var map = Game.Maps.Current.MapId;
        var set = new TestEventSet(texts.IsNone ? map.ToMapText() : texts, place, result, yes);
        Play(new TriggerChainEvent(set, 0, new EventSource(map, TriggerType.Normal)), answers);
        return Game.Observer.Texts.Any(x => x.StartsWith("text ", StringComparison.Ordinal));
    }

    public bool Visit(string service, params int[] answers) => Visit(service, StringSetId.None, answers);

    readonly List<AlbionTask> _tasks = []; // Including visits to shops that are still open

    /// <summary>Do something, and answer questions until nothing more happens</summary>
    public void Play(IEvent e, params int[] answers)
    {
        foreach (var member in Game.Party.StatusBarOrder) // The test could have changed something
            Game.Exchange.Raise(new InventoryChangedEvent(new InventoryId(member.Id)), null);

        var queue = new Queue<int>(answers);
        var task = Game.Exchange.RaiseA(e, null);
        if (!task.IsCompleted)
            _tasks.Add(task);

        for (int i = 0;; i++)
        {
            if (i > 200)
                throw new TimeoutException($"{e} never ends. {this}");

            var window = Game.Windows.OfType<Dialog>().Where(x => x is not InventoryScreen).MaxBy(x => x.Depth);
            switch (window)
            {
                case null when !IsScreenOpen && _tasks.Any(x => !x.IsCompleted): // A text of the chain
                    Raise(new DismissMessageEvent());
                    break;

                case null:
                    if (queue.Count > 0)
                        throw new InvalidOperationException($"Nobody wanted to know {string.Join(", ", queue)}. {this}");
                    if (Game.Observer.Errors.Count > 0)
                        throw new InvalidOperationException(string.Join(" | ", Game.Observer.Errors));
                    return;

                case TextDialog:
                case InvisibleWaitForClickDialog: // "pause 0", for example before the innkeeper opens his mouth
                    Raise(new DismissMessageEvent());
                    break;

                default:
                    if (!queue.TryDequeue(out var answer))
                        throw new InvalidOperationException($"No answer for {window}. {this}");

                    bool isNumber = window is NumericPromptDialog or ItemQuantityDialog;
                    if (answer != 0 || isNumber)
                        Raise(new RespondEvent(answer));
                    if (answer == 0 || isNumber)
                        Raise(new CloseWindowEvent());
                    break;
            }
        }
    }

    public bool IsScreenOpen => Game.Scene == SceneId.Inventory;
    public void Close(params int[] answers) => Play(new InventoryCloseEvent(), answers);

    // ------------------------------------------------------------------ merchants

    public Inventory Stock(MerchantId id) => (Inventory)Game.State.GetInventory((InventoryId)id);
    public IInventoryManager Trade => Game.Exchange.Resolve<IInventoryManager>();
    public ItemData Data(ItemId id) => Game.Assets.LoadItem(id);

    /// <summary>What the context menu would do</summary>
    public void Buy(MerchantId merchant, ItemId item, params int[] answers)
    {
        var slot = Stock(merchant).BackpackSlots.First(x => x.Item == item);
        Play(new InventorySellEvent((InventoryId)merchant, slot.Id.Slot), answers);
    }

    public ItemSlot Slot(string name, ItemId item) => Sheet(name).Inventory.EnumerateAll().First(x => x.Item == item);
    public void Sell(string name, ItemId item, params int[] answers)
    {
        var slot = Slot(name, item);
        Play(new InventorySellToMerchantEvent(slot.Id.Id, slot.Id.Slot), answers);
    }

    public ItemSlot Give(string name, ItemId item, int amount = 1)
    {
        var slot = Sheet(name).Inventory.BackpackSlots.First(x => x.Item.IsNone);
        slot.Item = item;
        slot.Amount = (ushort)amount;
        Game.Exchange.Raise(new InventoryChangedEvent(slot.Id.Id), null);
        return slot;
    }

    public ItemSlot Wear(string name, ItemSlotId slotId, ItemId item, ItemSlotFlags flags = 0)
    {
        var slot = Sheet(name).Inventory.GetSlot(slotId);
        slot.Item = item;
        slot.Flags = flags;
        Game.Exchange.Raise(new InventoryChangedEvent(slot.Id.Id), null);
        return slot;
    }

    public override string ToString() =>
        $"Messages: {string.Join(", ", Messages)}. Hints: {string.Join(", ", Hints)}. Questions: {string.Join(", ", Questions)}. Offers: {string.Join(", ", Offers)}";
}
