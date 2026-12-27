using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;

namespace UAlbion.Game.State.Player;

/// <summary>Gives somebody what the story has for him, also when his backpack is full</summary>
public interface IGiftManager
{
    /// <summary>
    /// Room is made if there is none (Modify_carried_items): what is worth least goes. The original throws it away without a word. Here
    /// somebody else of the party takes it, and it only stays behind when nobody has room for it. Nothing important ever goes.
    /// </summary>
    /// <returns>How many arrived. Less only if there is nothing that could go</returns>
    ushort Give(InventoryId id, ItemSlot gift);

    /// <summary>Tells the player what had to go since the last time. Done when he has read it</summary>
    AlbionTask Tell();
}
