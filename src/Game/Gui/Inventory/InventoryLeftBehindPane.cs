using System;
using System.Linq;
using UAlbion.Core;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;

namespace UAlbion.Game.Gui.Inventory;

/// <summary>
/// The things that lie on the ground after a fight, or that somebody gives back who leaves the party (APRES.C). There are 4 to 7 rows of them. The
/// original loses whatever doesn't fit; here the rows can be scrolled, with the wheel or with two buttons. "Take all" isn't in the original either.
/// </summary>
public class InventoryLeftBehindPane : UiElement
{
    const int Columns = 6;
    const int LeastRows = 4;
    const int MostRows = 7;
    const int Top = 13;
    const int SlotWidth = 17; // With the gap to the next one
    const int SlotHeight = 21;
    const int Bottom = 26; // Money and food are so far above the status bar

    readonly IInventory _inventory;
    readonly ItemSlotId[] _slots; // Doesn't change, whatever is taken: the others stay at their places
    readonly bool _hasGold;
    readonly bool _hasFood;
    int _firstRow;

    public InventoryLeftBehindPane(IInventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        On<ScrollWindowEvent>(e => Scroll(e.Lines + e.Pages * VisibleRows));
        On<UiScrollEvent>(e => Scroll(-Math.Sign(e.Delta)));
        _inventory = inventory;
        _hasGold = inventory.Gold.Amount > 0;
        _hasFood = inventory.Rations.Amount > 0;

        // The equipment of somebody who leaves was put into the backpack before. What didn't fit is shown below.
        var all = inventory.Id.Type == InventoryType.CombatLoot
            ? Enumerable.Range(0, Formats.Assets.Inv.Inventory.LootSlotCount).Select(Formats.Assets.Inv.Inventory.LootSlot)
            : Enumerable.Range(0, (int)ItemSlotId.NormalSlotCount).Concat(Enumerable.Range((int)ItemSlotId.Neck, ItemSlotId.LeftFinger - ItemSlotId.Neck + 1)).Select(x => (ItemSlotId)x);
        var slots = all.ToArray();
        int used = Array.FindLastIndex(slots, x => !inventory.GetSlot(x).Item.IsNone) + 1;
        int rows = used == 0 ? 0 : Math.Max(LeastRows, (used + Columns - 1) / Columns);
        _slots = slots[..Math.Min(slots.Length, rows * Columns)];
        Build();
    }

    int Rows => _slots.Length / Columns;
    int VisibleRows => Math.Min(Rows, MostRows);

    void Scroll(int rows)
    {
        int first = Math.Clamp(_firstRow + rows, 0, Rows - VisibleRows);
        if (first == _firstRow)
            return;

        _firstRow = first;
        RemoveAllChildren();
        Build();
    }

    void Build()
    {
        int width = Columns * SlotWidth + 1;
        int left = (135 - width) / 2 - 1;
        var pane = new FixedPositionStacker();
        pane.Add(new UiSpriteElement(Base.Picture.LootPile), 0, 0);
        pane.Add(new Header(Base.SystemText.Combat_ItemsLeftBehind), 3, 1, 132, 12);

        if (Rows > 0)
        {
            for (int i = 0; i < VisibleRows * Columns; i++)
                pane.Add(Slot(_slots[_firstRow * Columns + i]), left + 1 + i % Columns * SlotWidth, Top + 1 + i / Columns * SlotHeight, SlotWidth - 1, SlotHeight - 1);

            if (Rows > VisibleRows)
            {
                int bar = left + width + 3, height = VisibleRows * SlotHeight;
                pane.Add(new Button("<").OnClick(() => Scroll(-1)), bar, Top, 12, 12);
                pane.Add(new ScrollBar(Formats.Assets.CommonColor.BlueGrey1, 4, () => (_firstRow, Rows, VisibleRows)) { Scroll = x => Scroll(x - _firstRow) }, bar + 4, Top + 14, 4, height - 28);
                pane.Add(new Button(">").OnClick(() => Scroll(1)), bar, Top + height - 12, 12, 12);
            }
        }

        // With seven rows there is only room for the button between money and food, and that has to be made
        int bottom = UiConstants.ActiveAreaExtents.Height - Bottom;
        bool isFull = VisibleRows == MostRows;
        if (_hasGold)
            pane.Add(Slot(ItemSlotId.Gold), isFull ? 3 : left - 1, bottom);
        if (_hasFood)
            pane.Add(Slot(ItemSlotId.Rations), isFull ? 135 - 37 : left + width - 36, bottom);
        pane.Add(new Button((UiElement)new UiTextBuilder(TextId.From(Base.UAlbionString.TakeAll)).Center()).OnClick(() => Raise(new InventoryTakeAllEvent(_inventory.Id))),
            isFull ? 40 : 20, isFull ? bottom + 1 : bottom - 15, isFull ? 56 : 95, isFull ? 22 : 13); // Two lines in some languages, where it is narrow
        AttachChild(pane);
    }

    LogicalInventorySlot Slot(ItemSlotId slotId) => new(new InventorySlotId(_inventory.Id, slotId)) { IsLeftBehind = true };
}
