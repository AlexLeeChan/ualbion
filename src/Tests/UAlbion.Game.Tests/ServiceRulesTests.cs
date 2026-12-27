using System;
using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Sheets;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>What services cost and what they are good for. Prices are in tenths of a gold piece.</summary>
public class ServiceRulesTests
{
    [Theory]
    [InlineData(PlayerCondition.Intoxicated, 40)]
    [InlineData(PlayerCondition.Poisoned, 75)]
    [InlineData(PlayerCondition.Blind, 100)]
    [InlineData(PlayerCondition.Insane, 120)]
    [InlineData(PlayerCondition.Ill, 150)]
    [InlineData(PlayerCondition.Unconscious, 0)]
    [InlineData(PlayerCondition.Exhausted, 0)]
    [InlineData(PlayerCondition.Paralysed, 0)]
    [InlineData(PlayerCondition.Fleeing, 0)]
    [InlineData(PlayerCondition.Panicking, 0)]
    [InlineData(PlayerCondition.Asleep, 0)]
    [InlineData(PlayerCondition.Irritated, 0)]
    public void EveryIllnessHasItsPriceTest(PlayerCondition condition, int percent)
    {
        Assert.Equal(percent, ServiceRules.CurePrice(condition, 100));
        Assert.Equal(percent * 3 / 2, ServiceRules.CurePrice(condition, 150));
        Assert.Equal(percent > 0, ServiceRules.CurableConditions(condition.ToFlag()).Contains(condition));
    }

    [Theory]
    [InlineData(12, 75, 32, 11)] // 9 + 2
    [InlineData(20, 100, 30, 22)]
    [InlineData(1, 50, 0, 1)] // Never nothing
    [InlineData(13, 50, 14, 6)] // Rounded down, both
    public void RecoveryTest(int maximum, int percent, int attribute, int expected) =>
        Assert.Equal(expected, ServiceRules.Recovery(maximum, percent, attribute));

    [Theory]
    [InlineData(0, 7, true)]
    [InlineData(3, 4, true)]
    [InlineData(4, 8, false)]
    [InlineData(12, 8, false)]
    [InlineData(18, 8, false)]
    [InlineData(19, 12, true)]
    [InlineData(23, 8, true)]
    public void SleepingTimeTest(int hour, int expected, bool untilDawn)
    {
        Assert.Equal(expected, ServiceRules.SleepingTime(hour, false, out var isUntilDawn));
        Assert.Equal(untilDawn, isUntilDawn);
        Assert.Equal(8, ServiceRules.SleepingTime(hour, true, out isUntilDawn)); // Underground nobody sees the sun
        Assert.False(isUntilDawn);
    }

    [Theory]
    [InlineData(10, 25, 100, 4)]
    [InlineData(3, 25, 100, 3)]
    [InlineData(10, 25, 24, 0)]
    [InlineData(10, 0, 0, 10)]
    public void AffordableTest(int wanted, int price, int gold, int expected) =>
        Assert.Equal(expected, ServiceRules.Affordable(wanted, price, gold));

    static int[] Pay(int change, bool stopEarly, params int[] held) => ServiceRules.Share(held, change, stopEarly);

    [Fact]
    public void EveryonePaysTheSameTest()
    {
        Assert.Equal([91, 41, 21], Pay(-27, false, 100, 50, 30));
        Assert.Equal([100, 50, 29], Pay(-1, false, 100, 50, 30)); // What can't be divided is left to the last one
        Assert.Equal([0, 6, 8], Pay(-6, false, 0, 10, 10));
        Assert.Equal([5, 5, 6], Pay(16, false, 0, 0, 0));
        Assert.Equal([1, 2], Pay(0, false, 1, 2));
        Assert.Equal([0, 0], Pay(-10, false, 3, 4)); // There isn't more
        Assert.Equal([ServiceRules.MaxCarried, 20], Pay(20, false, ServiceRules.MaxCarried, 0));
    }

    [Fact]
    public void WhoHasMorePaysForTheOthersTest()
    {
        Assert.Equal([81, 0, 0], Pay(-27, false, 100, 3, 5));
        Assert.Equal([91, 0, 0], Pay(-27, true, 100, 3, 5)); // The original forgets the rest
        Assert.Equal([0, 0, 81], Pay(-27, false, 3, 5, 100));
        Assert.Equal([0, 0, 81], Pay(-27, true, 3, 5, 100));
    }

    [Fact]
    public void NothingGetsLostTest()
    {
        var random = new Random(4);
        for (int i = 0; i < 1000; i++)
        {
            var held = Enumerable.Range(0, random.Next(1, 7)).Select(_ => random.Next(4) == 0 ? 0 : random.Next(200)).ToArray();
            int total = held.Sum();
            int change = random.Next(-total, 500);
            var result = ServiceRules.Share(held, change);
            Assert.Equal(total + change, result.Sum());
            Assert.All(result, x => Assert.InRange(x, 0, ServiceRules.MaxCarried));
        }
    }

    [Fact]
    public void NobodyTeachesDeletedSpellsTest()
    {
        int Count(SpellClass school) => Enumerable.Range(0, 30).Count(x => ServiceRules.IsRealSpell(school, x));
        Assert.Equal(18, Count(SpellClass.DjiKas));
        Assert.Equal(9, Count(SpellClass.DjiKantos));
        Assert.Equal(10, Count(SpellClass.Druid));
        Assert.Equal(15, Count(SpellClass.OquloKamulos));
        Assert.Equal(0, Count(SpellClass.ZombieMagic));
    }
}
