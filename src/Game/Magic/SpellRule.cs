using System.Collections.Generic;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Magic;

public enum SpellKind
{
    // At home and in a fight
    Healing, // Percent of the maximum life

    // Outside of fights
    Cure, // One condition
    Restoration, // Nearly all conditions, and life
    Rest, // The same as a perfect night
    Light,
    MapView,

    // In a fight, at people
    Damage, // Life points
    Frost, // Life points, and the victim can't do anything for a while
    Dazzle, // Blind for a while
    Condition, // Until the end of the fight, or longer
    Fear, // Panic, monsters lose courage
    Haste,
    Rage,
    Shield, // Against blows and magic, for some hours
    ShieldForCaster,
    Destruction, // Nothing is left of the victim
    MassDestruction, // Chooses its victims itself
    StealLife, // Percent of the maximum
    StealMagic,
    Blink, // To another square

    // In a fight, for squares or everybody
    Trap,
    RemoveTrap,
    LifeView, // The life points of the monsters
    Withdrawal
}

/// <summary>What a spell does. Costs, level, targets and the places where it works stand in the data of the game.</summary>
/// <param name="Kind">The effect</param>
/// <param name="Value">What a perfect spell does, see the kinds</param>
/// <param name="Condition">What it causes or cures</param>
/// <param name="Immune">Kinds of creatures that it doesn't work on (bits)</param>
/// <param name="Only">The only kinds of creatures that it works on</param>
/// <param name="CanBeResisted">Nearly all spells can be</param>
/// <param name="Stays">A trap that goes off more than once</param>
public sealed record SpellRule(
    SpellKind Kind,
    int Value = 0,
    PlayerCondition? Condition = null,
    int Immune = 0,
    int Only = SpellRule.AnyCreature,
    bool CanBeResisted = true,
    bool Stays = false)
{
    const int AnyCreature = 0xffff;
    const int Demons = 0x44;
    const int EndMonsters = 0x80;

    /// <summary>
    /// All 52 spells that can be learned and the four of the zombies. The others in the data of the game were never
    /// finished, e.g. the levitation.
    /// </summary>
    static readonly Dictionary<SpellId, SpellRule> Rules = new()
    {
        // Dji-Kas
        [Base.Spell.ThornSnare] = new(SpellKind.Condition, Condition: PlayerCondition.Paralysed),
        [Base.Spell.Hurry] = new(SpellKind.Haste),
        [Base.Spell.ViewOfLife] = new(SpellKind.LifeView),
        [Base.Spell.FrostSplinter] = new(SpellKind.Frost, 27, Immune: EndMonsters),
        [Base.Spell.FrostCrystal] = new(SpellKind.Frost, 18, Immune: EndMonsters),
        [Base.Spell.FrostAvalanche] = new(SpellKind.Frost, 27, Immune: EndMonsters),
        [Base.Spell.LightHealing] = new(SpellKind.Healing, 25),
        [Base.Spell.BlindingSpark] = new(SpellKind.Dazzle),
        [Base.Spell.BlindingRay] = new(SpellKind.Dazzle),
        [Base.Spell.BlindingStorm] = new(SpellKind.Dazzle),
        [Base.Spell.SleepSpores] = new(SpellKind.Condition, Condition: PlayerCondition.Asleep),
        [Base.Spell.ThornTrap] = new(SpellKind.Trap, 24),
        [Base.Spell.RemoveTrapDK] = new(SpellKind.RemoveTrap),
        [Base.Spell.HealIntoxication] = new(SpellKind.Cure, Condition: PlayerCondition.Intoxicated),
        [Base.Spell.HealBlindness] = new(SpellKind.Cure, Condition: PlayerCondition.Blind),
        [Base.Spell.HealPoisoning] = new(SpellKind.Cure, Condition: PlayerCondition.Poisoned),
        [Base.Spell.Fungification] = new(SpellKind.Damage, 120),
        [Base.Spell.Light] = new(SpellKind.Light),

        // Dji-Kantos
        [Base.Spell.Regeneration] = new(SpellKind.Restoration, 100),
        [Base.Spell.MapView] = new(SpellKind.MapView),
        [Base.Spell.Lifebringer] = new(SpellKind.Restoration, 100),
        [Base.Spell.Teleporter] = new(SpellKind.Blink),
        [Base.Spell.HealingDC] = new(SpellKind.Healing, 60),
        [Base.Spell.QuickWithdrawal] = new(SpellKind.Withdrawal),
        [Base.Spell.GoddessWrath] = new(SpellKind.MassDestruction, Immune: EndMonsters),
        [Base.Spell.Irritation] = new(SpellKind.Condition, Condition: PlayerCondition.Irritated),
        [Base.Spell.Recuperation] = new(SpellKind.Rest),

        // Druids
        [Base.Spell.Berserk] = new(SpellKind.Rage),
        [Base.Spell.BanishDemon] = new(SpellKind.Destruction, Only: Demons),
        [Base.Spell.BanishDemons] = new(SpellKind.Destruction, Only: Demons),
        [Base.Spell.DemonExodus] = new(SpellKind.Destruction, Only: Demons),
        [Base.Spell.SmallFireball] = new(SpellKind.Damage, 16),
        [Base.Spell.MagicShield] = new(SpellKind.Shield),
        [Base.Spell.HealingD] = new(SpellKind.Healing, 40),
        [Base.Spell.Boasting] = new(SpellKind.Fear),
        [Base.Spell.Shock] = new(SpellKind.Fear),
        [Base.Spell.Panic] = new(SpellKind.Fear),

        // Oqulo Kamulos
        [Base.Spell.Fireball] = new(SpellKind.Damage, 22),
        [Base.Spell.LightningStrike] = new(SpellKind.Damage, 33, CanBeResisted: false),
        [Base.Spell.FireRain] = new(SpellKind.Damage, 22),
        [Base.Spell.Thunderbolt] = new(SpellKind.Damage, 36),
        [Base.Spell.FireHail] = new(SpellKind.Damage, 20),
        [Base.Spell.Thunderstorm] = new(SpellKind.Damage, 40),
        [Base.Spell.LightningTrap] = new(SpellKind.Trap, 30, Stays: true),
        [Base.Spell.BigLightningTrap] = new(SpellKind.Trap, 30, Stays: true),
        [Base.Spell.LightningMine] = new(SpellKind.Trap, 42),
        [Base.Spell.BigLightningMine] = new(SpellKind.Trap, 42),
        [Base.Spell.StealLife] = new(SpellKind.StealLife, 30),
        [Base.Spell.StealMagic] = new(SpellKind.StealMagic, 30),
        [Base.Spell.PersonalProtection] = new(SpellKind.ShieldForCaster),
        [Base.Spell.KamulosGaze] = new(SpellKind.Destruction, Immune: EndMonsters),
        [Base.Spell.RemoveTrapKK] = new(SpellKind.RemoveTrap),

        // Zombies
        [Base.Spell.ZombiePanic] = new(SpellKind.Condition, Condition: PlayerCondition.Panicking),
        [Base.Spell.ZombiePoisonBreeze] = new(SpellKind.Condition, Condition: PlayerCondition.Poisoned),
        [Base.Spell.ZombieIrritation] = new(SpellKind.Condition, Condition: PlayerCondition.Irritated),
        [Base.Spell.ZombiePlagueBreeze] = new(SpellKind.Condition, Condition: PlayerCondition.Ill)
    };

    /// <summary>Null if the spell doesn't exist</summary>
    public static SpellRule Get(SpellId id) => Rules.GetValueOrDefault(id);
    public static IReadOnlyCollection<SpellId> All => Rules.Keys;

    /// <summary>These need a whole row of squares</summary>
    public static bool IsForRowOfSquares(SpellId id) => id == Base.Spell.BigLightningTrap || id == Base.Spell.BigLightningMine;

    /// <summary>Everything that <see cref="SpellKind.Restoration"/> cures</summary>
    public const PlayerConditions Restored =
        PlayerConditions.Poisoned | PlayerConditions.Ill | PlayerConditions.Paralysed | PlayerConditions.Intoxicated | PlayerConditions.Blind |
        PlayerConditions.Panicking | PlayerConditions.Asleep | PlayerConditions.Insane | PlayerConditions.Irritated;
}
