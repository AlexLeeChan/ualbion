using System;
using UAlbion.Formats;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Inventory;

public class InventoryInspector : GameComponent
{
    public InventoryInspector()
    {
        On<InventoryExamineEvent>(Examine);
    }

    void Examine(InventoryExamineEvent e)
    {
        var item = Assets.LoadItem(e.ItemId);
        if (item == null)
            return;
        var details = Open(depth => new InventoryDetailsDialog(item, e.Slot, depth));
        details.MoreWanted += (_, _) =>
        {
            var name = item.Spell.IsNone ? null : Resolve<ITextFormatter>().Format(Resolve<ISpellManager>().GetSpellOrDefault(item.Spell).Name);
            Open(depth => new InventoryMoreDetailsDialog(item, e.Slot, name, depth));
        };
    }

    // With the other windows, so that Escape closes it first, and not the backpack behind it
    T Open<T>(Func<int, T> build) where T : ModalDialog => TryResolve<IDialogManager>() is { } dialogs ? dialogs.AddDialog(build) : AttachChild(build(1));
}
