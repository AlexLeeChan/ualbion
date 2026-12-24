using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;

namespace UAlbion.Game.Magic;

/// <summary>What somebody can do with a spell that he knows</summary>
public enum SpellState
{
    Possible,
    WrongPlace,
    CostsLife, // There aren't enough spell points, the rest has to be paid with life points
    TooExpensive // Not even all his life would be enough
}

/// <summary>A line in the window where spells are chosen</summary>
/// <param name="Spell">The spell</param>
/// <param name="State">Whether it can be cast</param>
/// <param name="Strength">How well he knows it, in percent</param>
/// <param name="Count">How many times he could cast it now, null at the wrong place</param>
/// <param name="PriceInLife">What it costs in addition to all his spell points</param>
public sealed record SpellChoice(SpellData Spell, SpellState State, int Strength, int? Count, int PriceInLife)
{
    /// <summary>All spells that somebody knows, also those that are useless at the moment</summary>
    public static IReadOnlyList<SpellChoice> ListFor(ICharacterSheet sheet, SpellEnvironments place, Func<SpellId, SpellData> load)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return sheet.Magic.KnownSpells
            .Where(x => SpellRule.Get(x) != null)
            .Select(load)
            .Where(x => x != null && (sheet.Magic.SpellClasses & x.Class.ToFlag()) != 0)
            .OrderBy(x => x.Class)
            .ThenBy(x => x.OffsetInClass)
            .Select(x => For(sheet, x, place))
            .ToList();
    }

    static SpellChoice For(ICharacterSheet sheet, SpellData spell, SpellEnvironments place)
    {
        sheet.Magic.SpellStrengths.TryGetValue(spell.Id, out var skill);
        int strength = Math.Max(1, skill / 100);
        if ((spell.Environments & place) == 0)
            return new SpellChoice(spell, SpellState.WrongPlace, strength, null, 0);

        int points = sheet.Magic.SpellPoints.Current;
        int price = MagicRules.PriceInLife(spell.Cost, points, sheet.Attributes.Stamina.Current);
        if (price > sheet.Combat.LifePoints.Current)
            return new SpellChoice(spell, SpellState.TooExpensive, strength, 0, price);

        return price > 0
            ? new SpellChoice(spell, SpellState.CostsLife, strength, 1, price)
            : new SpellChoice(spell, SpellState.Possible, strength, spell.Cost == 0 ? 1 : points / spell.Cost, 0);
    }
}

/// <summary>Let the player choose a spell. The result is the index, or -1 if he doesn't want to cast any.</summary>
public class SpellPromptEvent(IReadOnlyList<SpellChoice> choices) : GameEvent, IQueryEvent<int>
{
    public IReadOnlyList<SpellChoice> Choices { get; } = choices;
}
