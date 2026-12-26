using System;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;

namespace UAlbion.Game.State;

/// <summary>
/// In older versions of ours a knife of the Iskai went to the tail of people who have none. Nobody could see or take it any more, but it counted
/// in fights. It comes back into the backpack, or into the right hand if there is no room.
/// </summary>
public static class HiddenTailRepair
{
    /// <returns>What was done, or null if there was nothing to do</returns>
    public static string Repair(SavedGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        int found = 0, back = 0;
        foreach (var (id, sheet) in game.Sheets)
        {
            if (id.Type != AssetType.PartySheet || sheet.Race == PlayerRace.Iskai || sheet.Inventory?.GetSlot(ItemSlotId.Tail) is not { Item.IsNone: false } tail)
                continue;

            found++;
            var room = sheet.Inventory.BackpackSlots.Append(sheet.Inventory.GetSlot(ItemSlotId.RightHand)).FirstOrDefault(x => x.Item.IsNone);
            if (room == null)
                continue;

            room.Set(tail.Item, tail.Amount, tail.Flags);
            room.Charges = tail.Charges;
            room.Enchantment = tail.Enchantment;
            tail.Clear();
            back++;
        }

        return found > 0 ? $"This saved game is from an older version: {back} of {found} things on the tail of people without one can be seen again" : null;
    }
}
