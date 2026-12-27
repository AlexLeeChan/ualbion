using UAlbion.Formats.Assets.Inv;

namespace UAlbion.Game.Events.Inventory;

/// <summary>Somebody's things can be taken by the party, and whatever it doesn't want stays behind</summary>
public interface ILeftBehindEvent
{
    InventoryId Source { get; }
}
