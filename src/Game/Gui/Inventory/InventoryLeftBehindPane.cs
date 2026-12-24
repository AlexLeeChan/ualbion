using System;
using System.Linq;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Gui.Controls;

namespace UAlbion.Game.Gui.Inventory;

/// <summary>What somebody who has left the party gives back</summary>
public class InventoryLeftBehindPane : UiElement
{
    const int Columns = 6;

    public InventoryLeftBehindPane(IInventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);

        // His equipment was put into the backpack before. What didn't fit is shown below.
        var backpack = Enumerable.Range(0, (int)ItemSlotId.NormalSlotCount).Select(x => (ItemSlotId)x);
        var worn = Enumerable.Range((int)ItemSlotId.Neck, ItemSlotId.LeftFinger - ItemSlotId.Neck + 1).Select(x => (ItemSlotId)x).Where(x => !inventory.GetSlot(x).Item.IsNone);
        var rows = backpack.Concat(worn)
            .Chunk(Columns)
            .Select(x => (IUiElement)new HorizontalStacker(x.Select(y => (IUiElement)Slot(inventory, y)).ToArray()))
            .ToArray();

        var background = new FixedPositionStacker();
        background.Add(new UiSpriteElement(Base.Picture.LootPile), 0, 0);
        AttachChild(background);
        AttachChild(new VerticalStacker(
            new Header(Base.SystemText.Combat_ItemsLeftBehind),
            new ButtonFrame(new VerticalStacker(rows)) { Theme = ButtonTheme.InventoryOuterFrame, Padding = -1 },
            new Spacing(0, rows.Length > 4 ? 38 : 78),
            new HorizontalStacker(
                Slot(inventory, ItemSlotId.Gold),
                new Spacing(40, 0),
                Slot(inventory, ItemSlotId.Rations))
        ) { Greedy = false });
    }

    static LogicalInventorySlot Slot(IInventory inventory, ItemSlotId slotId) =>
        new(new InventorySlotId(inventory.Id, slotId)) { IsLeftBehind = true };
}
