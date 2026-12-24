using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game.Entities;

/// <summary>
/// The menu of the right mouse button on a map (MAP_PUM.C). What isn't possible at the moment is grey, and tells why when it is clicked.
/// </summary>
class MapMenu(ITextFormatter tf)
{
    public List<ContextMenuOption> Options { get; } = [];

    public void Add(Base.SystemText name, IEvent e, ContextMenuGroup group, Base.SystemText? obstacle = null) =>
        Options.Add(obstacle is { } reason
            ? new ContextMenuOption(tf.Center().Ink(Base.Ink.Gray).Format(name), new HoverTextEvent(tf.Format(reason)), group, true)
            : new ContextMenuOption(tf.Center().Format(name), e, group));

    /// <summary>What keeps the leader from a deed, wherever he is. Null if nothing does</summary>
    public static Base.SystemText? GetObstacle(TriggerTypes deed, IPlayer leader)
    {
        if (leader == null)
            return null;

        if (deed == TriggerTypes.TalkTo)
            return leader.Id == Base.PartyMember.Mellthas ? Base.SystemText.PartyPopup_MellthasCannotSpeak : null;

        if (deed != TriggerTypes.Take)
            return null;

        if (PartyEncumbrance.IsOverloaded(leader))
            return Base.SystemText.MapPopup_CannotCarryThatMuch;

        return leader.Effective.Inventory.Slots.Take((int)ItemSlotId.NormalSlotCount).All(x => !x.Item.IsNone)
            ? Base.SystemText.MapPopup_NoSpaceLeft
            : null;
    }

    /// <summary>One can wait in towns and camp in the wilderness, but neither in houses nor in the spaceship</summary>
    public void AddRest(IMap map)
    {
        bool isSpaceship = map?.MapData != null && (map.MapData.Flags & MapFlags.TorontoAutomap) != 0;
        Base.SystemText? obstacle = map?.IsPartyWatched == true ? Base.SystemText.MapPopup_ItsTooDangerousHere : null;
        switch (map?.MapData?.RestMode ?? RestMode.NoResting)
        {
            case RestMode.Wait:
                Add(Base.SystemText.MapPopup_Wait, new PartyWaitEvent(), ContextMenuGroup.Actions2, obstacle);
                break;
            case RestMode.RestEightHours or RestMode.RestUntilDawn when !isSpaceship:
                Add(Base.SystemText.MapPopup_Rest, new RestEvent(0), ContextMenuGroup.Actions2, obstacle); // 0 = as long as it takes
                break;
        }
    }
}
