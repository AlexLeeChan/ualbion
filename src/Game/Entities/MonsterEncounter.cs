using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.Entities;

/// <summary>
/// A fight that somebody on the map begins. The map and everybody on it sleep until it is over and hear nothing of its result,
/// so whoever begins it has to wait for it.
/// </summary>
abstract class MonsterEncounter : Component // For the context, which decides who gets the result
{
    /// <returns>Has the party won?</returns>
    public static async AlbionTask<bool> Begin(EventExchange exchange, Component monster, MonsterGroupId group, AssetId id)
    {
        var old = Context;
        var context = new EventContext(new EventSource(id, TriggerType.Normal), null);
        Context = context;
        var fight = exchange.RaiseA(new EncounterEvent(group, CombatBackgroundId.None), monster);
        Context = old;
        await fight;
        return context.LastEventResult;
    }
}
