using System;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Combat;
using UAlbion.Game.Magic;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Game.Tests;

// Short names like A1 beside the tests number the rules of the original.
public class MagicRulesTests
{
    [Theory] // G2
    [InlineData(0, 1)]
    [InlineData(149, 1)]
    [InlineData(150, 2)]
    [InlineData(1000, 10)]
    [InlineData(5049, 50)]
    [InlineData(5050, 51)]
    [InlineData(10000, 100)]
    public void StrengthTest(int skill, int expected) => Assert.Equal(expected, MagicRules.Strength(skill));

    [Theory] // G3
    [InlineData(0, 85, 340)]
    [InlineData(1000, 85, 1340)]
    [InlineData(9900, 85, 10000)]
    [InlineData(5000, 0, 5000)]
    public void PractiseTest(int skill, int talent, int expected) => Assert.Equal(expected, MagicRules.Practise(skill, talent));

    [Theory] // G5
    [InlineData(14, 14, 0, 0)] // Enough points
    [InlineData(14, 4, 0, 20)] // 200 % without any stamina
    [InlineData(14, 4, 60, 11)] // 110 %
    [InlineData(14, 4, 100, 5)]
    [InlineData(14, 4, 133, 0)] // 1 % at least, but of ten points
    [InlineData(160, 0, 200, 1)]
    public void PriceInLifeTest(int cost, int points, int stamina, int expected) => Assert.Equal(expected, MagicRules.PriceInLife(cost, points, stamina));

    [Theory] // G10
    [InlineData(50, 0, 0, 50)]
    [InlineData(50, 20, 0, 30)]
    [InlineData(50, 20, 50, 20)] // A shield of 50 % makes 30 of it
    [InlineData(50, 50, 0, 0)]
    [InlineData(50, 0, 100, 50)] // Somebody without any resistance isn't helped by a shield
    [InlineData(10, 90, 0, 0)]
    public void DefenceTest(int strength, int resistance, int shield, int expected) => Assert.Equal(expected, MagicRules.StrengthAfterDefence(strength, resistance, shield));

    [Theory]
    [InlineData(100, 60, 100, 60)]
    [InlineData(12, 25, 50, 1)] // 1.5
    [InlineData(35, 25, 50, 4)] // 4.375
    [InlineData(3, 25, 1, 1)] // At least 1
    public void HealingTest(int maximum, int percent, int strength, int expected) => Assert.Equal(expected, MagicRules.Healing(maximum, percent, strength));

    [Theory] // D1
    [InlineData(10, 100, 11)]
    [InlineData(10, 50, 6)]
    [InlineData(10, 5, 2)]
    [InlineData(3, 100, 4)]
    [InlineData(3, 50, 2)]
    public void RoundsTest(int rounds, int strength, int expected) => Assert.Equal(expected, MagicRules.Rounds(rounds, strength));

    [Theory]
    [InlineData(100, 35)]
    [InlineData(50, 22)]
    [InlineData(1, 10)]
    public void LostCourageTest(int strength, int expected) => Assert.Equal(expected, MagicRules.LostCourage(strength));

    static void RegisterSpells()
    {
        AssetMapping.GlobalIsThreadLocal = true;
        AssetMapping.Global.Clear().RegisterAssetType(typeof(Base.Spell), AssetType.Spell);
    }

    [Fact]
    public void EverySpellHasARuleTest()
    {
        RegisterSpells();
        Assert.Equal(52 + 4, SpellRule.All.Count);
        Assert.Null(SpellRule.Get(Base.Spell.Levitation)); // Never finished
        Assert.Null(SpellRule.Get(Base.Spell.HealParalysis));

        // Whatever happens on the battlefield can be seen there
        var visible = SpellRule.All.Where(x => SpellRule.Get(x).Kind is not (SpellKind.Healing or SpellKind.Cure or SpellKind.Restoration or SpellKind.Rest or SpellKind.Light or SpellKind.MapView));
        Assert.Equal(visible.OrderBy(x => x.Id), SpellShows.All.OrderBy(x => x.Id));
    }

    // ------------------------------------------------------------------ levels

    static CharacterSheet Sheet(int experience, int level = 1)
    {
        var sheet = new CharacterSheet(new SheetId(AssetType.PartySheet, 1))
        {
            PlayerClass = PlayerClass.Pilot,
            Level = (byte)level,
            LifePointsPerLevel = 12,
            SpellPointsPerLevel = 4,
            TrainingPointsPerLevel = 10,
            LevelsPerActionPoint = 5
        };
        sheet.Combat.LifePoints = new CharacterAttribute();
        sheet.Magic.SpellPoints = new CharacterAttribute();
        sheet.Combat.ExperiencePoints = experience;
        (sheet.Combat.LifePoints.Current, sheet.Combat.LifePoints.Max) = (7, 30); // More than a pilot of level 1 should have
        (sheet.Magic.SpellPoints.Current, sheet.Magic.SpellPoints.Max) = (3, 5);
        sheet.Combat.TrainingPoints = 2;
        return sheet;
    }

    [Fact] // L2 to L4
    public void NewLevelTest()
    {
        var sheet = Sheet(3025); // Level 11 of a pilot
        sheet.Magic.SpellClasses = Formats.Assets.SpellClasses.DjiKas;
        Assert.Equal(10 * 10, SheetApplier.TryRaiseLevel(sheet, 65));
        Assert.Equal(11, sheet.Level);
        Assert.Equal((7, 11 * 12), (sheet.Combat.LifePoints.Current, sheet.Combat.LifePoints.Max));
        Assert.Equal((3, 11 * (4 + 2)), (sheet.Magic.SpellPoints.Current, sheet.Magic.SpellPoints.Max));
        Assert.Equal(102, sheet.Combat.TrainingPoints);
        Assert.Equal(2, sheet.Combat.ActionPoints);
        Assert.Null(SheetApplier.TryRaiseLevel(sheet, 65)); // Only once
    }

    [Fact]
    public void WithoutMagicTheSpellPointsStayTest()
    {
        var sheet = Sheet(250);
        Assert.NotNull(SheetApplier.TryRaiseLevel(sheet, 65));
        Assert.Equal(5, sheet.Magic.SpellPoints.Max);
    }

    [Fact]
    public void NobodyLosesALevelTest()
    {
        var sheet = Sheet(0, 7);
        Assert.Null(SheetApplier.TryRaiseLevel(sheet, 0));
        Assert.Equal(7, sheet.Level);
    }

    [Fact]
    public void LastLevelTest()
    {
        var sheet = Sheet(int.MaxValue, 48);
        Assert.Equal(20, SheetApplier.TryRaiseLevel(sheet, 0));
        Assert.True(SheetApplier.IsAtTheTop(sheet));
    }
}
