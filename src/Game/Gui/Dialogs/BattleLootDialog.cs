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
/// If there is no room for them, the character screen is open to throw something else away.
/// </summary>
public class BattleLootDialog : QuestionDialog
{
    const int LinesPerPage = 7; // More don't fit between the experience and the status bar together with the buttons
    readonly List<ItemSlot> _slots;
    readonly AlbionTaskCore<bool> _source = new("BattleLootDialog.Show");
    bool _isAsking;
    int _page;

    public BattleLootDialog(int depth, IReadOnlyList<ItemSlot> items, int gold, int rations)
        : base(DialogPositioning.Center, depth)
    {
        ArgumentNullException.ThrowIfNull(items);
        _slots = [.. items];
        AddPiles(AssetId.Gold, gold);
        AddPiles(AssetId.Rations, rations);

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
        _slots.Sort((x, y) => IsVital(y).CompareTo(IsVital(x))); // Nobody should have to look for what he has to take
        Rebuild(); // Also after coming back from the things of the party
    }

    bool IsVital(ItemSlot slot) => slot.Item.Type == AssetType.Item && (Assets.LoadItem(slot.Item)?.Flags & ItemFlags.PlotItem) != 0;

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
            int lastPage = (_slots.Count - 1) / LinesPerPage;
            _page = Math.Clamp(_page, 0, lastPage);
            contents.Add(new GroupingFrame(new VerticalStacker(_slots
                .Skip(_page * LinesPerPage)
                .Take(LinesPerPage)
                .Select(x => (IUiElement)new Button(new UiText(new LiteralText(Describe(x)))).OnClick(() => Take([x], true)))
                .ToList())));

            if (lastPage > 0)
            {
                contents.Add(new HorizontalStacker(
                    new Button("<").OnClick(() => Turn(-1)),
                    new SimpleText($"{_page + 1} / {lastPage + 1}").Center(),
                    new Button(">").OnClick(() => Turn(1))));
            }

            contents.Add(new Spacing(0, 3));
        }

        contents.Add(new Button(new UiText(tf.Center().NoWrap().Format(TextId.From(Base.UAlbionString.TakeAll)))).OnClick(() => Take([.. _slots], false)));

        // In the original this window is a part of the character screen, so there is a way to make room for something
        contents.Add(new Button(Base.SystemText.PartyPopup_CharacterScreen).OnClick(() =>
        {
            if (!_isAsking)
                Raise(new InventoryOpenEvent(Resolve<IParty>().Leader.Id));
        }));
        contents.Add(new Button(Base.SystemText.MsgBox_CloseWindow).OnClick(() => _ = Close()));
        AttachChild(new DialogFrame(new Padding(new VerticalStacker(contents), 3)) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }

    void Turn(int pages)
    {
        _page += pages;
        Rebuild();
    }

    static string Plain(IText text) => string.Concat(text.GetBlocks().Select(x => x.Text));
    string Describe(ItemSlot slot)
    {
        var tf = Resolve<ITextFormatter>();
        if (slot.Item == AssetId.Gold)
            return Plain(tf.Format(Base.SystemText.Gold_NNGold, slot.Amount / 10, slot.Amount % 10));
        if (slot.Item == AssetId.Rations)
            return Plain(tf.Format(Base.SystemText.Gold_NRations, slot.Amount));

        var item = Assets.LoadItem(slot.Item);
        var name = item == null ? slot.Item.ToString() : Assets.LoadStringSafe(item.Name);
        return slot.Amount > 1 ? $"{name} x{slot.Amount}" : name;
    }

    /// <param name="slots">The things to take</param>
    /// <param name="canBeTooHeavy">In the original nobody asks for the weight here, whoever takes too much can't walk any
    /// more. That is all right for one thing that the player wants, but not for everything at once.</param>
    void Take(IReadOnlyList<ItemSlot> slots, bool canBeTooHeavy)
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
                if (manager.TryGiveItems(id, slot, null, canBeTooHeavy) > 0)
                    Raise(new InventoryChangedEvent(id));
            }
        }

        _slots.RemoveAll(x => x.Item.IsNone);
        if (_slots.Count == 0)
            Finish();
        else
            Rebuild();
    }

    protected override void Cancel() => _ = Close();
    protected override void Respond(int number) { } // Taking something is done with the mouse

    async AlbionTask Close()
    {
        if (_isAsking)
            return;

        if (_slots.Count > 0)
        {
            _isAsking = true;
            bool canLeave = false;
            if (_slots.Any(IsVital))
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
