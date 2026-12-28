using System;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.State;

/// <summary>
/// Events of the original data that do something else than their text says. There is one: who throws one of the strange fruits into a mouth in the old building of the
/// Formers should have one less. The number of the thing and how many of it have changed places there, so the original wants to take 140 knives instead of one thing
/// number 140, nobody has that many, and the fruit stays. Of all the things that a chain asks for and takes, this is the only one where they differ (UsedThingTests).
/// </summary>
public static class OriginalEventFaults
{
    public static ChangeItemEvent Correct(ChangeItemEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ItemId fruit = Base.Item.Fruit;
        return e.Operation == NumericOperation.SubtractAmount && e.ItemId == (ItemId)Base.Item.Knife && e.Amount == fruit.Id
            ? new ChangeItemEvent(e.Target, fruit, NumericOperation.SubtractAmount, 1)
            : e;
    }
}
