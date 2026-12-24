using System.Collections.Generic;
using UAlbion.Formats;
using UAlbion.Config;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Combat;
using UAlbion.Game.State.Player;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>What the things somebody wears do to his values</summary>
public class EffectiveSheetTests
{
    static CharacterAttribute Value(int value) => new() { Current = (ushort)value, Max = 99 };
    static readonly Dictionary<ItemId, ItemData> Items = [];

    static CharacterSheet Person()
    {
        AssetMapping.GlobalIsThreadLocal = true;
        AssetMapping.Global.Clear()
            .RegisterAssetType(typeof(Base.Item), AssetType.Item)
            .RegisterAssetType(typeof(Base.PartySheet), AssetType.PartySheet);

        Items.Clear();
        Items[Base.Item.Sword] = new ItemData(Base.Item.Sword) { TypeId = ItemType.CloseRangeWeapon, Damage = 8, SkillType = Skill.Melee, SkillBonus = 15 };
        Items[Base.Item.LeatherArmor] = new ItemData(Base.Item.LeatherArmor)
        {
            TypeId = ItemType.Armor,
            Protection = 5,
            SkillTax1Type = Skill.Ranged,
            SkillTax1 = 10,
            SkillTax2Type = Skill.CriticalChance,
            SkillTax2 = 3,
            AttributeType = PhysicalAttribute.Speed,
            AttributeBonus = 7
        };

        var id = (SheetId)Base.PartySheet.Tom;
        return new CharacterSheet(id)
        {
            Inventory = new Inventory(new InventoryId(id)),
            Attributes =
            {
                Strength = Value(42), Intelligence = Value(50), Dexterity = Value(40), Speed = Value(20),
                Stamina = Value(30), Luck = Value(20), MagicResistance = Value(0), MagicTalent = Value(0)
            },
            Skills = { CloseCombat = Value(35), RangedCombat = Value(4), CriticalChance = Value(0), LockPicking = Value(11) },
            Combat = { LifePoints = Value(12), BaseAttack = 4, BonusAttack = 12, BaseDefense = 2, BonusDefense = 25 },
            Magic = { SpellPoints = Value(0) }
        };
    }

    static IEffectiveCharacterSheet Effective(CharacterSheet sheet)
        => EffectiveSheetCalculator.GetEffectiveSheet(sheet, new VarSet("Test"), x => Items[x]);

    [Fact]
    public void TheUnusedNumbersOfTheFileAreIgnored()
    {
        var sheet = Person();
        var x = Effective(sheet);
        Assert.Equal(4, DamageCalculator.TotalAttack(x.Combat));
        Assert.Equal(2, DamageCalculator.TotalDefense(x.Combat));
        Assert.Equal(4, x.DisplayDamage);
        Assert.Equal(2, x.DisplayProtection);

        sheet.Inventory.RightHand.Set(Base.Item.Sword, 1);
        sheet.Inventory.Chest.Set(Base.Item.LeatherArmor, 1);
        x = Effective(sheet);
        Assert.Equal(12, DamageCalculator.TotalAttack(x.Combat));
        Assert.Equal(7, DamageCalculator.TotalDefense(x.Combat));
        Assert.Equal(12, x.DisplayDamage);
        Assert.Equal(7, x.DisplayProtection);
        Assert.Equal(12, sheet.Combat.BonusAttack); // Still there for saving
        Assert.Equal(25, sheet.Combat.BonusDefense);
    }

    [Fact]
    public void ASkillNeverFallsBelowZero()
    {
        var sheet = Person();
        sheet.Inventory.Chest.Set(Base.Item.LeatherArmor, 1);
        var x = Effective(sheet);
        Assert.Equal(0, x.Skills.RangedCombat.Current); // 4 - 10
        Assert.Equal(0, x.Skills.CriticalChance.Current); // 0 - 3
        Assert.Equal(27, x.Attributes.Speed.Current);
        Assert.Equal(35, x.Skills.CloseCombat.Current);
    }

    [Fact]
    public void ACurseTurnsTheBonusRound()
    {
        var sheet = Person();
        sheet.Inventory.RightHand.Set(Base.Item.Sword, 1);
        Assert.Equal(50, Effective(sheet).Skills.CloseCombat.Current);

        sheet.Inventory.RightHand.Flags |= ItemSlotFlags.Cursed;
        Assert.Equal(20, Effective(sheet).Skills.CloseCombat.Current);
        Assert.Equal(12, Effective(sheet).DisplayDamage); // The damage stays

        // The malus of an armour isn't a bonus
        sheet.Skills.RangedCombat.Current = 40;
        sheet.Inventory.Chest.Set(Base.Item.LeatherArmor, 1, ItemSlotFlags.Cursed);
        Assert.Equal(30, Effective(sheet).Skills.RangedCombat.Current);
        Assert.Equal(13, Effective(sheet).Attributes.Speed.Current);
    }
}
