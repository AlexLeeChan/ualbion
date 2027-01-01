using System;
using UAlbion.Api.Eventing;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.State;

/// <summary>
/// On the Toronto Joe opens the door of the sickbay on his way to Tom. In older versions of this program he could be with him without having come through it: whoever arrived
/// in the minutes of the morning in which he stands beside the bed met him at once, although it is night when Tom wakes up. Then nothing opened the door any
/// more. In such a game it is open now, just as if Joe had passed by.
/// </summary>
public static class SickbayDoorRepair
{
    const int Joe = 0; // Person on the map
    const int DoorIsShut = 2, DoorOpens = 4, JoeJoins = 7; // Event chains. The second one switches off the first one and itself
    const byte DoorX = 34, DoorY = 15; // Where Joe sets off the second one
    static readonly MapId Map = Base.Map.TorontoDiscoveryWithJoe;

    /// <returns>What was done, or null if there was nothing to do</returns>
    public static string Repair(SavedGame game, IAssetManager assets)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(assets);
        // Can be from the original, see MapFlagRepair. If that finds out that it is ours the game gets a mark, but only behind us: then it is helped when it is loaded the next time
        if (game.Mark == 0)
            return null;

        if (!game.IsChainDisabled(Map, JoeJoins) || !game.IsNpcDisabled(Map, Joe) || game.IsChainDisabled(Map, DoorIsShut) || game.IsChainDisabled(Map, DoorOpens))
            return null;

        if (assets.LoadMap(Map) is not BaseMapData map || map.GetFirstNode(DoorOpens) is var first && first >= map.Events.Count)
            return null;

        for (IEventNode node = map.Events[first]; node != null; node = node.Next)
        {
            switch (node.Event)
            {
                case ChangeIconEvent { Scope: EventScope.RelPerm } e:
                    var value = e.ChangeType == IconChangeType.Chain ? map.GetFirstNode(e.Value) : e.Value; // As LogicalMap.Modify
                    game.PermanentMapChanges.Update(Map, (byte)(DoorX + e.X), (byte)(DoorY + e.Y), e.ChangeType, e.Layers, value);
                    break;
                case EventChainOffEvent { Operation: SwitchOperation.Set } e:
                    game.SetChainDisabled(Map, e.ChainNumber, true);
                    break;
            }
        }

        return "This saved game is from an older version: the door of the sickbay is open now, as Joe has come in";
    }
}
