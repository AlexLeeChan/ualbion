using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities;

/// <summary>What the menu of the map does to somebody on it, the counterpart of <see cref="Map2D.TriggerMapTileEvent"/></summary>
[Event("trigger_person", "Do something to somebody on the map (as the context-menu verbs do).")]
public class TriggerPersonEvent(TriggerType type, byte npcNum) : Event
{
    [EventPart("type")] public TriggerType Type { get; } = type;
    [EventPart("npcNum")] public byte NpcNum { get; } = npcNum;

    /// <param name="exchange">Of the map</param>
    /// <param name="chain">What happens, or null</param>
    internal async AlbionTask Run(EventExchange exchange, TriggerChainEvent chain)
    {
        if (chain == null)
            return;

        if (Type == TriggerType.UseItem)
        {
            if (await AskForItem(exchange) is not { } item)
                return;

            chain = new TriggerChainEvent(chain.EventSet, chain.EntryPoint, chain.Source) { UsedItem = item };
        }

        await exchange.RaiseA(chain, null);
    }

    /// <summary>One of the things of the leader, or null</summary>
    internal static async AlbionTask<ItemId?> AskForItem(EventExchange exchange)
    {
        var prompt = ItemPromptEvent.ForThingsOf(exchange.Resolve<IParty>().Leader.Effective.Inventory, new StringId((TextId)Base.SystemText.MapPopup_UseWhichItem));
        int choice = await exchange.RaiseQueryA(prompt, null);
        return choice < 0 ? null : (ItemId)prompt.Options[choice].Slot.Item;
    }
}
