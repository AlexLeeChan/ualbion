using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events.Inventory;

/// <summary>
/// The screen with the things, the chest or the shop is gone. <see cref="InventoryCloseEvent"/> only asks for that, e.g. it
/// closes the window in front and nothing else.
/// </summary>
public class InventoryClosedEvent : GameEvent;
