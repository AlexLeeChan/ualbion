using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>The party gets or pays gold together</summary>
[Event("share_gold", "Give gold to the party, or take it when negative, in equal shares")]
public class SharePartyGoldEvent(int amount) : GameEvent
{
    [EventPart("amount", "in tenths of a gold piece")] public int Amount { get; } = amount;
}

/// <summary>The party gets or uses rations together</summary>
[Event("share_food", "Give rations to the party, or take them when negative, in equal shares")]
public class SharePartyFoodEvent(int amount) : GameEvent
{
    [EventPart("amount")] public int Amount { get; } = amount;
}
