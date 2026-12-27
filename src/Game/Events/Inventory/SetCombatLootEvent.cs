using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events.Inventory;

/// <summary>What is left behind after a fight. It isn't in any saved game, as nobody can save meanwhile</summary>
public record SetCombatLootEvent(Formats.Assets.Inv.Inventory Loot) : EventRecord;
