using System;
using System.Collections.Generic;

namespace UAlbion.Game.Combat;

/// <summary>
/// The order of a round: the highest speed first. Among equals it isn't the first one in the list who begins: that depends
/// on the way of sorting, so it has to be the one of the original (compare over a distance that is halved again and again).
/// </summary>
public static class InitiativeOrder
{
    public static void Sort<T>(IList<T> list, Func<T, int> getSpeed)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(getSpeed);

        for (int gap = list.Count / 2; gap > 0; gap /= 2)
        {
            for (int start = 0; start < list.Count - gap; start++)
            {
                for (int i = start; i >= 0 && getSpeed(list[i]) < getSpeed(list[i + gap]); i -= gap)
                    (list[i], list[i + gap]) = (list[i + gap], list[i]);
            }
        }
    }
}
