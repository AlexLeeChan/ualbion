using System;

namespace UAlbion.Game.Magic;

/// <summary>The calculations that all spells have in common. The strength of a spell is given in percent.</summary>
public static class MagicRules
{
    /// <summary>How well somebody can know a spell. A hundredth of it is the strength.</summary>
    public const int MaxSkill = 10000;

    /// <summary>Things always cast their spell with this strength</summary>
    public const int ItemStrength = 50;

    /// <summary>What talent somebody needs for one point that he gets with each spell</summary>
    const int SkillPerTalent = 4;

    public static int Strength(int skill) => Math.Max(1, (skill + 50) / 100);

    /// <summary>Everybody gets better each time he casts a spell</summary>
    public static ushort Practise(int skill, int magicTalent) => (ushort)Math.Clamp(skill + SkillPerTalent * magicTalent, 0, MaxSkill);

    /// <summary>The spell points that somebody doesn't have are paid with life points, fewer if he has a lot of stamina.</summary>
    public static int PriceInLife(int cost, int spellPoints, int stamina) => spellPoints >= cost
        ? 0
        : (cost - spellPoints) * Math.Max(1, (100 - stamina) * 3 / 2 + 50) / 100;

    /// <summary>What is left of a spell after the victim has defended itself. 0 = nothing at all</summary>
    /// <param name="strength">Of the spell</param>
    /// <param name="resistance">Magic resistance, with everything the victim wears</param>
    /// <param name="shield">How much stronger a magic shield makes the resistance, in percent</param>
    public static int StrengthAfterDefence(int strength, int resistance, int shield) => Math.Max(0, strength - resistance - resistance * shield / 100);

    /// <summary>The part of something that a spell reaches, at least 1</summary>
    public static int Part(int whole, int strength) => Math.Max(1, whole * strength / 100);

    /// <summary>Life points that a spell gives back</summary>
    /// <param name="maximum">Maximum life</param>
    /// <param name="percent">What a perfect spell heals</param>
    /// <param name="strength">Of the spell</param>
    public static int Healing(int maximum, int percent, int strength) => Math.Max(1, maximum * percent * strength / (100 * 100));

    /// <summary>How long an effect lasts in a fight. The round in which it begins counts.</summary>
    public static int Rounds(int rounds, int strength) => Part(rounds, strength) + 1;

    /// <summary>What fear takes away from the courage of a monster</summary>
    public static int LostCourage(int strength) => 10 + 25 * strength / 100;
}
