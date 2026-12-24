using System;

namespace UAlbion.Formats.Assets.Sheets;

public interface ICharacterSkills
{
    ICharacterAttribute CloseCombat { get; }
    ICharacterAttribute RangedCombat { get; }
    ICharacterAttribute CriticalChance { get; }
    ICharacterAttribute LockPicking { get; }

    ICharacterAttribute GetSkill(Skill skill) => skill switch
    {
        Skill.Melee => CloseCombat,
        Skill.Ranged => RangedCombat,
        Skill.CriticalChance => CriticalChance,
        Skill.LockPicking => LockPicking,
        _ => throw new ArgumentOutOfRangeException(nameof(skill), skill, null)
    };
}