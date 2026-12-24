using UAlbion.Formats;
using UAlbion.Game.Events.Inventory;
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
        var details = AttachChild(new InventoryDetailsDialog(item, e.Slot));
        details.Closed += (_, _) => RemoveChild(details);
        details.MoreWanted += (_, _) =>
        {
            var name = item.Spell.IsNone ? null : Resolve<ITextFormatter>().Format(Resolve<ISpellManager>().GetSpellOrDefault(item.Spell).Name);
            var more = AttachChild(new InventoryMoreDetailsDialog(item, e.Slot, name));
            more.Closed += (_, _) => RemoveChild(more);
        };
    }
}
