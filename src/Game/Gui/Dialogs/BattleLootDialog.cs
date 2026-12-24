using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>
/// The things that are left behind after a fight. A click on one of them takes it, "take all" as much as the party can
/// carry. Whatever is still here when the window closes is lost, so it asks first, and vital things have to come along.
/// </summary>
public class BattleLootDialog : ModalDialog
{
    readonly List<ItemSlot> _slots;
    readonly AlbionTaskCore<bool> _source = new("BattleLootDialog.Show");
    bool _isAsking;

    public BattleLootDialog(int depth, IReadOnlyList<ItemSlot> items, int gold, int rations)
        : base(DialogPositioning.Center, depth)
    {
        ArgumentNullException.ThrowIfNull(items);
        _slots = [.. items];
        AddPiles(AssetId.Gold, gold);
        AddPiles(AssetId.Rations, rations);

        OnAsync<DismissMessageEvent>(_ => Close());
        On<UiRightClickEvent>(e =>
        {
            e.Propagating = false;
            _ = Close();
        });
    }

    public AlbionTask Done => _source.Task.AsUntyped;
    public IReadOnlyList<ItemSlot> Slots => _slots;

    // A slot can't hold more than this
    void AddPiles(ItemId item, int amount)
    {
        for (; amount > 0; amount -= ItemSlot.Unlimited)
            _slots.Add(new ItemSlot(default).Set(item, (ushort)Math.Min(amount, ItemSlot.Unlimited)));
    }

    protected override void Subscribed()
    {
        base.Subscribed();
        Rebuild();
    }

    void Rebuild()
    {
        RemoveAllChildren();
        var tf = Resolve<ITextFormatter>();
        var contents = new List<IUiElement>
        {
            new UiTextBuilder((TextId)Base.SystemText.Combat_ItemsLeftBehind).Center(),
            new Spacing(0, 3)
        };

        if (_slots.Count > 0)
        {
            contents.Add(new GroupingFrame(new VerticalStacker(_slots
                .Select(x => (IUiElement)new Button(new UiText(new LiteralText(Describe(x)))).OnClick(() => Take([x])))
                .ToList())));
            contents.Add(new Spacing(0, 3));
        }

        contents.Add(new Button(new UiText(tf.Center().NoWrap().Format(TextId.From(Base.UAlbionString.TakeAll)))).OnClick(() => Take([.. _slots])));
        contents.Add(new Button(Base.SystemText.MsgBox_CloseWindow).OnClick(() => _ = Close()));
        AttachChild(new DialogFrame(new Padding(new VerticalStacker(contents), 3)) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }

    string Describe(ItemSlot slot)
    {
        if (slot.Item == AssetId.Gold)
            return $"{(decimal)slot.Amount / 10:0.#} gold";
        if (slot.Item == AssetId.Rations)
            return $"{slot.Amount} rations";

        var item = Assets.LoadItem(slot.Item);
        var name = item == null ? slot.Item.ToString() : Assets.LoadStringSafe(item.Name);
        return slot.Amount > 1 ? $"{name} x{slot.Amount}" : name;
    }

    void Take(IReadOnlyList<ItemSlot> slots)
    {
        if (_isAsking)
            return;

        var manager = Resolve<IInventoryManager>();
        foreach (var slot in slots)
        {
            foreach (var member in Resolve<IParty>().WalkOrder)
            {
                if (slot.Item.IsNone)
                    break;

                var id = new InventoryId(member.Id);
                if (manager.TryGiveItems(id, slot, null) > 0)
                    Raise(new InventoryChangedEvent(id));
            }
        }

        _slots.RemoveAll(x => x.Item.IsNone);
        if (_slots.Count == 0)
            Finish();
        else
            Rebuild();
    }

    async AlbionTask Close()
    {
        if (_isAsking)
            return;

        if (_slots.Count > 0)
        {
            _isAsking = true;
            bool isVital = _slots.Any(x => x.Item.Type == AssetType.Item && (Assets.LoadItem(x.Item)?.Flags & ItemFlags.PlotItem) != 0);
            bool canLeave = false;
            if (isVital)
                await RaiseA(new ShowMessageEvent((TextId)Base.SystemText.Combat_YouveLeftAVitalItem));
            else
                canLeave = await RaiseQueryA(new YesNoPromptEvent(Base.SystemText.Combat_DoYouWantToLeaveTheRestOfTheItems));

            _isAsking = false;
            if (!canLeave)
                return;
        }

        Finish();
    }

    void Finish()
    {
        if (_source.IsCompleted)
            return;

        Remove();
        _source.SetResult(true);
    }
}
