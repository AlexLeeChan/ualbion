using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;

namespace UAlbion.Game;

/// <summary>
/// What the people who sell a service ask for it, and what one gets. All prices are in tenths of a gold piece.
/// </summary>
public static class ServiceRules
{
    /// <summary>More gold or food than this doesn't fit into anybody's pockets.</summary>
    public const int MaxCarried = short.MaxValue;

    /// <summary>Recovery of a night outside. At an inn the innkeeper decides.</summary>
    public const int CampRecoveryPercent = 50;

    /// <summary>What somebody eats when the party camps outside</summary>
    public const int RationsPerNight = 2;

    const int RestHours = 8;
    const int Dawn = 7;
    const int EndOfNight = 4;
    const int StartOfNight = 19;

    /// <summary>What the cure of an illness costs, as percentage of the healer's price. 0 = can't be cured.</summary>
    public static int CurePercent(PlayerCondition condition) => condition switch
    {
        PlayerCondition.Intoxicated => 40,
        PlayerCondition.Poisoned => 75,
        PlayerCondition.Blind => 100,
        PlayerCondition.Insane => 120,
        PlayerCondition.Ill => 150,
        _ => 0
    };

    public static IEnumerable<PlayerCondition> CurableConditions(PlayerConditions conditions) =>
        Enum.GetValues<PlayerCondition>().Where(x => CurePercent(x) > 0 && (conditions & x.ToFlag()) != 0);

    public static int CurePrice(PlayerCondition condition, int price) => CurePercent(condition) * price / 100;

    /// <summary>Examining and repairing depend on what the thing is worth, and are free for worthless things.</summary>
    public static int ItemServicePrice(int itemValue, int percent) => itemValue * percent / 100;

    /// <summary>How much of something the party can buy</summary>
    public static int Affordable(int wanted, int price, int gold) => price <= 0 ? wanted : Math.Min(wanted, gold / price);

    /// <summary>Life or spell points that come back in a night</summary>
    /// <param name="maximum">Of the points</param>
    /// <param name="percent">Quality of the bed</param>
    /// <param name="attribute">Stamina for life points, magic talent for spell points</param>
    public static int Recovery(int maximum, int percent, int attribute) =>
        Math.Max(1, maximum * percent / 100) + attribute / 15;

    /// <summary>During the night people sleep until dawn, otherwise and underground for eight hours.</summary>
    public static int SleepingTime(int hour, bool isUnderground, out bool untilDawn)
    {
        untilDawn = !isUnderground && (hour < EndOfNight || hour >= StartOfNight);
        if (!untilDawn)
            return RestHours;

        return hour < EndOfNight ? Dawn - hour : 24 - hour + Dawn;
    }

    /// <summary>
    /// There are many places for spells that were never finished or were taken out. Nobody can learn these.
    /// </summary>
    public static bool IsRealSpell(SpellClass school, int offsetInClass) => school switch
    {
        SpellClass.DjiKas => offsetInClass is 0 or >= 3 and <= 14 or >= 16 and <= 20,
        SpellClass.DjiKantos => offsetInClass is >= 0 and <= 5 or >= 8 and <= 10,
        SpellClass.Druid => offsetInClass is >= 0 and <= 9,
        SpellClass.OquloKamulos => offsetInClass is >= 0 and <= 14,
        _ => false
    };

    /// <summary>
    /// Everybody pays the same, or gets the same. Whoever has too little gives what he has, and the others pay the rest.
    /// </summary>
    /// <param name="held">What each of the party has</param>
    /// <param name="change">Positive if the party gets something</param>
    /// <param name="headsAtFirst">The original begins to share out food as if there were twice as many people. 0 = as many as there are</param>
    /// <param name="stopEarly">In the original the rest is forgotten when those who come last can't pay their share</param>
    /// <returns>What each of the party has afterwards</returns>
    public static int[] Share(IReadOnlyList<int> held, int change, bool stopEarly = false, int headsAtFirst = 0)
    {
        ArgumentNullException.ThrowIfNull(held);
        var result = held.ToArray();
        int left = Math.Abs(change);
        int heads = headsAtFirst > 0 ? headsAtFirst : held.Count;
        int Room(int x) => change > 0 ? MaxCarried - x : x;

        while (left > 0)
        {
            int waiting = heads;
            for (int i = 0; i < result.Length && waiting > 0; i++)
            {
                int room = Room(result[i]);
                if (room == 0)
                    continue;

                int part = Math.Min(room, left / waiting);
                result[i] += Math.Sign(change) * part;
                left -= part;
                waiting--;
            }

            if (waiting == heads) // Nobody could take part
                break;

            heads = waiting;
            if (heads != 0)
                continue;

            if (stopEarly)
                break;

            heads = result.Count(x => Room(x) > 0);
            if (heads == 0)
                break;
        }

        return result;
    }

    /// <summary>A thing as it comes from the workshop</summary>
    public static ItemSlot NewItem(ItemData item, int amount)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new ItemSlot(new InventorySlotId(InventoryType.Temporary, 0, ItemSlotId.None))
        {
            Item = item.Id,
            Amount = (ushort)amount,
            Charges = item.Charges,
            Enchantment = item.EnchantmentCount,
            Flags = (ItemSlotFlags)((int)item.Flags >> 8)
        };
    }
}
