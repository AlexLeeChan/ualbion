using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.State.Player;

public interface IInventoryManager
{
    ReadOnlyItemSlot ItemInHand { get; }
    MerchantEvent ActiveMerchant { get; } // Null unless his shop is open
    TextId WhyNotBuy(InventorySlotId id); // The reason why something can't be bought from the active merchant, or none
    TextId WhyNotSell(InventorySlotId id); // The same for selling
    TextId WhyNotActivate(InventorySlotId id); // Why its spell can't be used at this place, or none
    InventoryAction GetInventoryAction(InventorySlotId id);
    int GetItemCount(InventoryId id, ItemId item);
    /// <summary>Why the clock, the compass or the monster eye can't be put on, or None if it can</summary>
    TextId WhyNotActivateSpecial(InventorySlotId id);
    /// <summary>Why somebody can't drink, read, learn or use a thing now, or none</summary>
    TextId WhyNotUse(InventorySlotId id);
    /// <summary>No place is left, heaps don't count</summary>
    bool IsBackpackFull(InventoryId id);
    /// <param name="canBeTooHeavy">In the original nobody asks for the weight before the party wants to walk. Only our "take all" does</param>
    ushort TryGiveItems(InventoryId id, ItemSlot donor, ushort? amount, bool canBeTooHeavy = true); // Return the number of items that were given
    ushort TryTakeItems(InventoryId id, ItemSlot acceptor, ItemId item, ushort? amount); // Return the number of items that were taken
    /// <summary>The right button: what is in the hand goes back to where it was taken from. False if there is nothing</summary>
    bool PutItemInHandBack();
    bool HasUseChain(ItemId itemId); // gates the context menu's generic "Use" verb
}