using System;
using UAlbion.Api.Settings;
using UAlbion.Config;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.State.Player;

public static class EffectiveSheetCalculator
{
    public static IEffectiveCharacterSheet GetEffectiveSheet(
        CharacterSheet sheet,
        IVarSet config,
        Func<ItemId, ItemData> getItem)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(getItem);

        var effective = new EffectiveCharacterSheet(sheet.Id)
        {
            // Names
            EnglishName = sheet.EnglishName,
            GermanName = sheet.GermanName,
            FrenchName = sheet.FrenchName,

            // Basic stats
            Type = sheet.Type,
            Gender = sheet.Gender,
            Race = sheet.Race,
            PlayerClass = sheet.PlayerClass,
            Age = sheet.Age,
            Level = sheet.Level,
            ExperienceReward = sheet.ExperienceReward,
            UnknownE = sheet.UnknownE, // crit-immunity / creature-class flags — combat reads these off Effective
            Morale = sheet.Morale,     // flee threshold (fcn.00051506)
            UnkownC = sheet.UnkownC,   // AI behaviour/strategy id (table 0x13e1f0)
            UnkownD = sheet.UnkownD,   // battle-view render class (bob/sway/translucency)

            // Display and behaviour
            Languages = sheet.Languages,
            SpriteId = sheet.SpriteId,
            UnusedGfxNum = sheet.UnusedGfxNum,
            PortraitId = sheet.PortraitId,
            EventSetId = sheet.EventSetId,
            WordSetId = sheet.WordSetId,
            Magic = sheet.Magic.DeepClone(),
            Inventory = sheet.Inventory?.DeepClone(),
            Attributes = sheet.Attributes.DeepClone(),
            Skills = sheet.Skills.DeepClone(),
            Combat = sheet.Combat.DeepClone(),
            Monster = sheet.Monster?.DeepClone()
        };

        ApplyWieldedItems(effective, getItem);
        CalculateTotalWeight(effective, config, getItem);

        return effective;
    }

    static void CalculateTotalWeight(EffectiveCharacterSheet sheet, IVarSet config, Func<ItemId, ItemData> getItem)
    {
        sheet.TotalWeight = 0;
        foreach (var itemSlot in sheet.Inventory.EnumerateAll())
        {
            if (itemSlot.Item.Type != AssetType.Item)
                continue;

            var item = getItem(itemSlot.Item);
            sheet.TotalWeight += itemSlot.Amount * item.Weight;
        }

        sheet.TotalWeight += (sheet.Inventory.Gold.Amount * V.Game.Inventory.GramsPerGold.Read(config)) / 10;
        sheet.TotalWeight += sheet.Inventory.Rations.Amount * V.Game.Inventory.GramsPerRation.Read(config);
        sheet.MaxWeight = sheet.Attributes.Strength.Current * V.Game.Inventory.CarryWeightPerStrength.Read(config);
    }

    static void ApplyWieldedItems(EffectiveCharacterSheet sheet, Func<ItemId, ItemData> getItem)
    {
        // In the files there is another number behind the damage and the protection, e.g. 12 and 25 for Tom.
        // The original never looks at them: only the person and the things it wears count.
        int damage = sheet.Combat.BaseAttack;
        int protection = sheet.Combat.BaseDefense;
        var attributes = new int[Enum.GetValues<PhysicalAttribute>().Length];
        var skills = new int[Enum.GetValues<Skill>().Length];

        foreach (var itemSlot in sheet.Inventory.EnumerateBodyParts())
        {
            if (itemSlot.Item.Type != AssetType.Item)
                continue;

            var item = getItem(itemSlot.Item);
            damage += item.Damage;
            protection += item.Protection;
            sheet.Combat.LifePoints.Max += item.LpMaxBonus;
            sheet.Magic.SpellPoints.Max += item.SpMaxBonus;

            // A curse turns the bonuses round
            int sign = (itemSlot.Flags & ItemSlotFlags.Cursed) != 0 ? -1 : 1;
            Count(attributes, (int)item.AttributeType, sign * item.AttributeBonus);
            Count(skills, (int)item.SkillType, sign * item.SkillBonus);
            Count(skills, (int)item.SkillTax1Type, -item.SkillTax1);
            Count(skills, (int)item.SkillTax2Type, -item.SkillTax2);
        }

        Add(sheet.Attributes.Strength, attributes[(int)PhysicalAttribute.Strength]);
        Add(sheet.Attributes.Intelligence, attributes[(int)PhysicalAttribute.Intelligence]);
        Add(sheet.Attributes.Dexterity, attributes[(int)PhysicalAttribute.Dexterity]);
        Add(sheet.Attributes.Speed, attributes[(int)PhysicalAttribute.Speed]);
        Add(sheet.Attributes.Stamina, attributes[(int)PhysicalAttribute.Stamina]);
        Add(sheet.Attributes.Luck, attributes[(int)PhysicalAttribute.Luck]);
        Add(sheet.Attributes.MagicResistance, attributes[(int)PhysicalAttribute.MagicResistance]);
        Add(sheet.Attributes.MagicTalent, attributes[(int)PhysicalAttribute.MagicTalent]);
        Add(sheet.Skills.CloseCombat, skills[(int)Skill.Melee]);
        Add(sheet.Skills.RangedCombat, skills[(int)Skill.Ranged]);
        Add(sheet.Skills.CriticalChance, skills[(int)Skill.CriticalChance]);
        Add(sheet.Skills.LockPicking, skills[(int)Skill.LockPicking]);

        sheet.Combat.BonusAttack = (short)(damage - sheet.Combat.BaseAttack);
        sheet.Combat.BonusDefense = 0;
        sheet.Combat.BaseDefense = (ushort)protection;
        sheet.DisplayDamage = damage;
        sheet.DisplayProtection = protection;
    }

    static void Count(int[] bonuses, int index, int bonus)
    {
        if (index < bonuses.Length)
            bonuses[index] += bonus;
    }

    static void Add(CharacterAttribute attribute, int bonus)
    {
        if (attribute != null)
            attribute.Current = (ushort)Math.Clamp(attribute.Current + bonus, 0, short.MaxValue);
    }
}
