using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Game.Events.Inventory;

namespace UAlbion.Game.Events;

/// <summary>Shows what is left behind after a won fight, and waits until the player closes the window.</summary>
public class ShowBattleLootEvent : GameEvent, ILeftBehindEvent
{
    public ShowBattleLootEvent(IReadOnlyList<ItemSlot> items, int gold, int rations)
    {
        Items = items;
        Gold = gold;
        Rations = rations;
    }

    public IReadOnlyList<ItemSlot> Items { get; }
    public int Gold { get; }
    public int Rations { get; }
    public InventoryId Source => InventoryId.CombatLoot;
}
