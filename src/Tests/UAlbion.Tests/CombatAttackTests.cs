using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Tests;
using Xunit;
using static UAlbion.Base.MonsterSheet;

namespace UAlbion.Tests;

// Blows, shots, breaking things, special attacks, conditions and traps. Short names like A1 beside the tests number the rules
// of the original.
[Collection(GameDataCollection.Name)]
public class CombatAttackTests
{
    /// <summary>Tom in the first row, and somebody right in front of him who can't do anything</summary>
    static TestFight Duel(Base.MonsterSheet kind = Skrinn1, params string[] others)
    {
        var fight = new TestFight(others);
        fight.Change("Tom", x => x.Skills.CloseCombat.Current = 100);
        fight.Start((kind, 12));
        fight.Change(12, x => x.Combat.BaseAttack = 0);
        return fight;
    }

    [GameDataFact] // A1
    public void NumberOfStrikesTest()
    {
        foreach (byte strikes in new byte[] { 0, 1, 3 })
        {
            var fight = Duel();
            fight.Change("Tom", x => x.Combat.ActionPoints = strikes);
            fight.Give("Tom", CombatAction.Melee, 12);
            fight.Round();
            Assert.Equal(Enumerable.Repeat(10, strikes), fight.Damages);

            fight.Change("Tom", x => x.Attributes.Speed.Current = 0);
            fight.Cast("Tom", Base.Spell.Hurry, 20);
            fight.Give("Tom", CombatAction.Melee, 12);
            fight.Round();
            Assert.Equal(2 * strikes, fight.Damages.Count());
        }
    }

    [Theory] // A2
    [InlineData(0, 0, false, false)]
    [InlineData(1, 1, true, true)]
    [InlineData(1, 2, false, true)]
    [InlineData(60, 60, true, true)]
    [InlineData(60, 61, false, true)]
    [InlineData(99, 99, true, true)]
    [InlineData(100, 99, true, false)]
    public void ProbeTest(int value, int roll, bool expected, bool isRolled)
    {
        var dice = new Dice();
        dice.Percent.Enqueue(roll);
        Assert.Equal(expected, dice.Probe(value, 100));
        Assert.Equal(isRolled ? 1 : 0, dice.Asked.Count);
    }

    [GameDataFact] // A2
    public void HitOrMissTest()
    {
        var fight = Duel();
        fight.Change("Tom", x => x.Skills.CloseCombat.Current = 60);
        fight.Give("Tom", CombatAction.Melee, 12);
        fight.Dice.Percent.Enqueue(60);
        fight.Round();
        Assert.Equal(90, fight.LifePoints(12));
        fight.Dice.Percent.Enqueue(61);
        Assert.Equal(2, fight.Round().Count); // Attacks, misses
        Assert.Equal(90, fight.LifePoints(12));
        Assert.Equal(CombatAction.Melee, fight.Order("Tom").Action);

        fight.Set(PlayerCondition.Blind, "Tom"); // Half of it
        fight.Dice.Percent.Enqueue(31);
        fight.Round();
        Assert.Equal(90, fight.LifePoints(12));
        fight.Dice.Percent.Enqueue(30);
        fight.Round();
        Assert.Equal(80, fight.LifePoints(12));
    }

    [GameDataFact] // A3, A4
    public void ThingsBreakTest()
    {
        var fight = new TestFight();
        fight.Item(Base.Item.Sword, x => x.BreakRate = 20);
        fight.Item(Base.Item.LeatherArmor, x => x.BreakRate = 20);
        fight.Change("Tom", x =>
        {
            x.Skills.CloseCombat.Current = 100;
            x.Combat.ActionPoints = 3;
            x.Attributes.Speed.Current = 10;
            x.Inventory.RightHand.Set(Base.Item.Sword, 1);
        });
        fight.Start((Skrinn1, 12));
        fight.Change(12, x =>
        {
            x.Combat.BaseAttack = 0;
            x.Inventory.Chest.Set(Base.Item.LeatherArmor, 1);
        });

        fight.Dice.Break = 21;
        fight.Give("Tom", CombatAction.Melee, 12);
        fight.Round();
        Assert.Equal(3, fight.Damages.Count());
        Assert.Equal(Base.Item.Sword, fight.Sheet("Tom").Inventory.RightHand.Item);

        // Both break at the first strike. It still does damage, but it is the last one
        fight.Dice.Break = 20;
        int before = fight.LifePoints(12);
        fight.Round();
        Assert.Single(fight.Damages);
        Assert.True(fight.LifePoints(12) < before);
        Assert.True(fight.Sheet("Tom").Inventory.RightHand.Item.IsNone);
        Assert.True(fight.Monster(12).Sheet.Inventory.Chest.Item.IsNone);
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);


        // They lie with the loot
        fight.Do(new CombatDamageEvent(12, 1000));
        var loot = fight.Game.Windows.OfType<Game.Gui.Dialogs.BattleLootDialog>().Single();
        Assert.Equal([(ItemId)Base.Item.Sword, (ItemId)Base.Item.LeatherArmor], loot.Slots.Select(x => x.Item));
        Assert.All(loot.Slots, x => Assert.Equal(ItemSlotFlags.Broken, x.Flags));
    }

    [GameDataFact] // A5
    public void CriticalHitTest()
    {
        var fight = Duel();
        fight.Change("Tom", x => x.Skills.CriticalChance.Current = 5);
        fight.Give("Tom", CombatAction.Melee, 12);
        fight.Dice.Percent.Enqueue(6);
        fight.Round();
        Assert.Equal(90, fight.LifePoints(12));
        fight.Dice.Percent.Enqueue(5);
        fight.Round();
        Assert.Null(fight.Monster(12));

        fight = Duel(AI); // Never this one
        fight.Change("Tom", x => x.Skills.CriticalChance.Current = 100);
        fight.Give("Tom", CombatAction.Melee, 12);
        fight.Round();
        Assert.Equal(90, fight.LifePoints(12));
    }

    [GameDataFact] // A6
    public void DamageAndProtectionTest()
    {
        var fight = Duel();
        fight.Change("Tom", x =>
        {
            x.Combat.BaseAttack = 20;
            (x.Attributes.Strength.Current, x.Attributes.Strength.Max) = (50, 100);
        });
        fight.Change(12, x => x.Combat.BaseDefense = 8);
        fight.Give("Tom", CombatAction.Melee, 12);
        fight.Round();
        Assert.Equal([14], fight.Damages); // 20 + 50 / 25 - 8

        fight.Dice.Variation = 0;
        fight.Round();
        Assert.Equal([7], fight.Damages); // 11 - 4

        fight.Change(12, x => x.Combat.BaseDefense = 100);
        fight.Round();
        Assert.Empty(fight.Damages);
        Assert.Equal(CombatAction.Melee, fight.Order("Tom").Action); // Perhaps next time
    }

    [GameDataFact] // A8, C1, C4
    public void SleepTest()
    {
        var fight = new TestFight("Drirr");
        fight.Place("Tom", 18);
        fight.Place("Drirr", 29);
        fight.Change("Tom", x => x.Skills.CloseCombat.Current = 100);
        fight.Start((Skrinn1, 12));
        fight.Change(12, x =>
        {
            x.Skills.CloseCombat.Current = 100;
            x.Combat.Conditions = PlayerConditions.Asleep;
        });

        // The monster sleeps on and on
        fight.Round();
        fight.Round();
        Assert.Empty(fight.Shown);
        Assert.Equal(PlayerConditions.Asleep, fight.Monster(12).Effective.Combat.Conditions);

        // Tom sleeps: his order is gone, he isn't lost, and no damage doesn't wake him up
        fight.Set(PlayerCondition.Asleep, "Tom");
        fight.Change(12, x => (x.Combat.Conditions, x.Combat.BaseAttack) = (0, 5));
        fight.Change("Tom", x => x.Combat.BaseDefense = 5);
        fight.Give("Tom", CombatAction.Melee, 12);
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);
        fight.Round();
        fight.Round();
        Assert.Equal(PlayerConditions.Asleep, fight.Conditions("Tom"));
        Assert.Equal(100, fight.LifePoints("Tom"));

        fight.Change("Tom", x => x.Combat.BaseDefense = 0);
        fight.Round();
        Assert.Equal(95, fight.LifePoints("Tom"));
        Assert.Equal(PlayerConditions.None, fight.Conditions("Tom"));
    }

    [GameDataFact] // A10, M2
    public void NobodyThereTest()
    {
        var fight = Duel();
        fight.Give("Tom", CombatAction.Melee, 12);
        fight.Change(12, x => (x.Morale, x.Attributes.Speed.Current) = (0, 60)); // Goes back before Tom's turn, two steps
        fight.Round();
        Assert.NotNull(fight.Monster(0));
        Assert.Contains(new CombatBlowEvent(12), fight.Shown); // Thin air
        Assert.Empty(fight.Damages);
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);

        fight.Change(0, x => x.ExperienceReward = 0);
        fight.Round();
        Assert.Equal(CombatResult.Victory, fight.Result); // And away
    }

    // ------------------------------------------------------------------ shooting

    static TestFight Archer(int arrowsInHand, int arrowsInPack)
    {
        var fight = new TestFight();
        fight.Change("Tom", x =>
        {
            x.Skills.RangedCombat.Current = 100;
            x.Combat.ActionPoints = 2;
            x.Inventory.RightHand.Set(Base.Item.Bow, 1);
            x.Inventory.LeftHand.Set(Base.Item.Arrow, (ushort)arrowsInHand);
            if (arrowsInPack > 0)
                x.Inventory.Slots[5].Set(Base.Item.Arrow, (ushort)arrowsInPack);
        });
        fight.Start((Skrinn1, 2));
        fight.Change(2, x => (x.Combat.BaseAttack, x.Combat.LifePoints.Current, x.Combat.LifePoints.Max) = (0, 900, 900));
        return fight;
    }

    [GameDataFact] // S1, S3, S5, S6
    public void ShootingTest()
    {
        var fight = Archer(1, 2);
        int kind = fight.Item(Base.Item.Arrow).AmmoAnim;
        int damage = 10 + fight.Item(Base.Item.Arrow).Damage + fight.Item(Base.Item.Bow).Damage;
        fight.Give("Tom", CombatAction.Ranged, 2);
        fight.Round();
        Assert.Equal([new CombatShotEvent(18, 2, kind), new CombatShotEvent(18, 2, kind)], fight.Shown.OfType<CombatShotEvent>());
        Assert.Equal([damage, damage], fight.Damages);
        var things = fight.Sheet("Tom").Inventory;
        Assert.True(things.Slots[5].Item.IsNone);
        Assert.Equal(1, things.LeftHand.Amount);

        // The last one is gone even if it doesn't hit, and there is no second shot
        fight.Change("Tom", x => x.Skills.RangedCombat.Current = 50);
        fight.Dice.Percent.Enqueue(99);
        fight.Round();
        Assert.Single(fight.Shown.OfType<CombatShotEvent>());
        Assert.Empty(fight.Damages);
        Assert.True(things.LeftHand.Item.IsNone);
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);
    }

    [GameDataFact] // S4
    public void ThrowingTest()
    {
        var fight = new TestFight();
        fight.Start((Brogg1, 0));
        fight.Change(0, x =>
        {
            x.Skills.RangedCombat.Current = 100;
            x.Inventory.RightHand.Set(Base.Item.Stone, 1);
            x.Inventory.Slots[0].Set(Base.Item.Stone, 1);
        });
        fight.Dice.Tactics.Enqueue(8);
        fight.Round();
        Assert.Equal([new CombatShotEvent(0, 18, 6)], fight.Shown.OfType<CombatShotEvent>());
        Assert.Contains(new CombatAnimationEvent(0, CombatAnimationId.Ranged), fight.Shown);
        Assert.Equal(100 - 10 - 2, fight.LifePoints("Tom")); // The strength of the monster and that of the stone
        var things = fight.Monster(0).Sheet.Inventory;
        Assert.True(things.Slots[0].Item.IsNone);
        Assert.Equal(1, things.RightHand.Amount);

        fight.Dice.Tactics.Enqueue(8);
        fight.Round();
        Assert.True(things.RightHand.Item.IsNone);
    }

    // ------------------------------------------------------------------ special attacks

    [GameDataTheory] // X1 to X3
    [InlineData(4, 0, PlayerConditions.Panicking)]
    [InlineData(5, 0, PlayerConditions.Panicking)]
    [InlineData(5, 1, PlayerConditions.Poisoned)]
    [InlineData(6, 0, PlayerConditions.Ill)]
    [InlineData(6, 1, PlayerConditions.Insane)]
    [InlineData(6, 2, PlayerConditions.Poisoned)]
    [InlineData(1, 0, PlayerConditions.None)]
    public void SpecialAttacksTest(byte tactic, int choice, PlayerConditions expected)
    {
        foreach (int roll in new[] { 10, 11 })
        {
            var fight = new TestFight("Drirr");
            fight.Place("Drirr", 29);
            fight.Start((Warniak1, 12));
            fight.Change(12, x => (x.UnkownC, x.Skills.CloseCombat.Current) = (tactic, 100));
            fight.Dice.Other = choice;
            fight.Dice.Percent.Enqueue(roll);
            fight.Round();
            Assert.Equal(90, fight.LifePoints("Tom"));
            Assert.Equal(roll == 10 ? expected : PlayerConditions.None, fight.Conditions("Tom"));
        }
    }

    [GameDataFact] // X4
    public void TheAiGivesUpTest()
    {
        // Of three members only one may be left
        foreach (bool isLast in new[] { false, true })
        {
            var fight = new TestFight("Drirr", "Sira");
            fight.Place("Tom", 29);
            fight.Place("Drirr", 18);
            fight.Place("Sira", 28);
            fight.Set(PlayerCondition.Unconscious, isLast ? ["Sira", "Tom"] : ["Sira"]);
            fight.Start((AI, 12));
            fight.Change(12, x => x.Skills.CloseCombat.Current = 100);
            fight.Round();
            Assert.Equal(90, fight.LifePoints("Drirr"));
            Assert.Equal(isLast ? CombatResult.Surrender : null, fight.Result);
        }
    }

    [GameDataFact] // M4
    public void ChoosingTheirVictimTest()
    {
        // The Kizz go for the weakest and stay with him
        var fight = new TestFight("Drirr", "Sira");
        fight.Change("Sira", x => x.Combat.LifePoints.Current = 50);
        fight.Start((Kizz1, 13));
        fight.Change(13, x => x.Skills.CloseCombat.Current = 100);
        fight.Round();
        Assert.Equal((100, 100, 40), (fight.LifePoints("Tom"), fight.LifePoints("Drirr"), fight.LifePoints("Sira")));
        fight.Change("Tom", x => x.Combat.LifePoints.Current = 11);
        fight.Round();
        Assert.Equal((11, 100, 30), (fight.LifePoints("Tom"), fight.LifePoints("Drirr"), fight.LifePoints("Sira")));

        // The AI never wants Tom
        fight = new TestFight("Drirr");
        fight.Start((AI, 12));
        fight.Change(12, x => x.Skills.CloseCombat.Current = 100);
        fight.Round();
        Assert.Equal((100, 90), (fight.LifePoints("Tom"), fight.LifePoints("Drirr")));

        // Everybody else takes whom he finds: here the second one
        fight = new TestFight("Drirr", "Sira");
        fight.Start((Skrinn1, 13));
        fight.Change(13, x => x.Skills.CloseCombat.Current = 100);
        fight.Dice.Other = 1;
        fight.Round();
        Assert.Equal((100, 90, 100), (fight.LifePoints("Tom"), fight.LifePoints("Drirr"), fight.LifePoints("Sira")));
    }

    [GameDataFact] // M6, M10
    public void ComingCloserTest()
    {
        var fight = new TestFight();
        fight.Place("Tom", 26);
        fight.Start((Skrinn1, 0), (Skrinn1, 13));
        fight.Change(0, x => x.Attributes.Speed.Current = 90);
        fight.Round();
        // Straight ahead, and to the side when that isn't possible any more. The other one comes later and can't get through
        Assert.Equal([6, 12, 18], fight.Shown.OfType<CombatWalkEvent>().First().Waypoints);
        Assert.NotNull(fight.Monster(19));
        fight.Round();
        Assert.NotNull(fight.Monster(18));
    }

    // ------------------------------------------------------------------ messages

    [GameDataFact]
    public void EveryMessageIsCompleteTest()
    {
        var fight = Duel();
        fight.Item(Base.Item.Sword);
        fight.Change("Tom", x => (x.Combat.ActionPoints, x.Attributes.Speed.Current) = (1, 40));
        fight.Change("Tom", x => x.Inventory.RightHand.Set(Base.Item.Sword, 1));
        fight.Change(12, x => (x.Combat.BaseAttack, x.Skills.CloseCombat.Current) = (7, 100));
        fight.Give("Tom", CombatAction.Melee, 12);
        var texts = fight.Round();
        var name = fight.Monster(12).Effective.GetName(Base.Language.English);
        var sword = fight.Game.Assets.LoadStringSafe(fight.Item(Base.Item.Sword).Name);

        // Tom attacks with his sword, damage, the monster attacks without anything, damage
        Assert.Equal(4, texts.Count);
        Assert.All(["Tom", name, sword], x => Assert.Contains(x, texts[0]));
        Assert.Contains(name, texts[1]);
        Assert.Contains((fight.Item(Base.Item.Sword).Damage + 10).ToString(), texts[1]);
        Assert.All(["Tom", name], x => Assert.Contains(x, texts[2]));
        Assert.All(["Tom", "7"], x => Assert.Contains(x, texts[3]));
        Assert.All(texts, x => Assert.DoesNotContain("{", x));
        Assert.All(texts, x => Assert.DoesNotContain("?", x));
    }

    [GameDataFact]
    public void AMessageStaysLongEnoughTest()
    {
        var fight = Duel();
        fight.Give("Tom", CombatAction.Melee, 12);
        V.User.Gameplay.CombatDelay.Write(fight.Game.Exchange.Resolve<UAlbion.Api.Settings.ISettings>(), 20);
        int before = fight.Texts.Count;
        fight.Game.Exchange.RaiseA(new BeginCombatRoundEvent(), null);
        fight.Wait(100, () => fight.Texts.Count == before + 1);
        fight.Wait(19);
        Assert.Equal(before + 1, fight.Texts.Count);
        fight.Wait(3);
        Assert.Equal(before + 2, fight.Texts.Count);
    }

    [GameDataFact] // M7
    public void MonstersPayWithTheirLifeTest()
    {
        var fight = new TestFight();
        fight.Start((Magician1, 0));
        fight.Change(0, x =>
        {
            x.Magic.KnownSpells.Clear();
            x.Magic.KnownSpells.Add(Base.Spell.LightningStrike);
            (x.Magic.SpellPoints.Current, x.Attributes.Stamina.Current, x.Attributes.MagicTalent.Current) = (4, 0, 50);
            x.Magic.SpellStrengths.Clear();
        });
        int cost = fight.Game.Assets.LoadSpell(Base.Spell.LightningStrike).Cost;
        fight.Dice.Tactics.Enqueue(0);
        fight.Round();
        Assert.Contains(new CombatAnimationEvent(0, CombatAnimationId.Magic), fight.Shown);
        Assert.Equal(0, fight.Battle.GetSpellPoints(fight.Monster(0)));
        Assert.Equal(100 - (cost - 4) * 2, fight.LifePoints(0));

        Assert.Equal(4 * 50, fight.Monster(0).Sheet.Magic.SpellStrengths[Base.Spell.LightningStrike]); // Practice

        // Without any points left he never tries again
        fight.Dice.Tactics.Enqueue(0);
        fight.Round();
        Assert.DoesNotContain(new CombatAnimationEvent(0, CombatAnimationId.Magic), fight.Shown);
    }

    [GameDataFact] // M7
    public void AMonsterThatCantPayGivesEverythingTest()
    {
        int price = 12; // For the 6 points that are missing
        foreach (int life in new[] { price, price - 5 }) // Exactly enough, too little
        {
            var fight = new TestFight();
            fight.Change("Tom", x => x.Skills.CloseCombat.Current = 100);
            fight.Start((Magician1, 12));
            fight.Change(12, x =>
            {
                x.Magic.KnownSpells.Clear();
                x.Magic.KnownSpells.Add(Base.Spell.LightningStrike);
                x.UnkownC = 1; // Otherwise he would go back
                (x.Magic.SpellPoints.Current, x.Attributes.Stamina.Current, x.Attributes.Speed.Current) = (4, 0, 50);
                (x.Combat.LifePoints.Current, x.ExperienceReward) = ((ushort)life, 77);
                x.Inventory.Slots[3].Set(Base.Item.BeastmastersKey, 1);
            });
            fight.Dice.Tactics.Enqueue(0);
            fight.Round();
            Assert.Contains(new CombatAnimationEvent(12, CombatAnimationId.Magic), fight.Shown);
            Assert.Equal((0, 0), (fight.LifePoints(12), fight.Battle.GetSpellPoints(fight.Monster(12)))); // And he is still there
            Assert.Null(fight.Result);

            // The next one who hurts him defeats him, and gets everything
            int before = fight.Sheet("Tom").Combat.ExperiencePoints;
            fight.Give("Tom", CombatAction.Melee, 12);
            fight.Round();
            Assert.Equal(CombatResult.Victory, fight.Result);
            fight.CloseTexts();
            Assert.Equal(before + 77, fight.Sheet("Tom").Combat.ExperiencePoints);
            Assert.Equal(Base.Item.BeastmastersKey, Assert.Single(fight.Game.Windows.OfType<Game.Gui.Dialogs.BattleLootDialog>()).Slots[0].Item);
        }
    }

    [GameDataFact] // M7
    public void ASpellForARowGoesWhereMostAreTest()
    {
        foreach (bool inFront in new[] { true, false })
        {
            var fight = new TestFight("Drirr", "Sira");
            fight.Place("Tom", inFront ? 18 : 24);
            fight.Place("Drirr", inFront ? 19 : 25);
            fight.Place("Sira", inFront ? 29 : 23);
            fight.Start((Magician1, 0));
            fight.Change(0, x =>
            {
                x.Magic.KnownSpells.Clear();
                x.Magic.KnownSpells.Add(Base.Spell.FireRain);
                x.Magic.SpellPoints.Current = 100;
                x.Magic.SpellStrengths[Base.Spell.FireRain] = 10000;
            });
            fight.Dice.Tactics.Enqueue(0);
            fight.Round();
            Assert.Equal(inFront ? [18, 19] : [24, 25], fight.Shown.OfType<CombatHitEvent>().Select(x => x.TileIndex));
        }
    }

    [GameDataFact] // M2
    public void NobodyGoesBackToASquareOfHisWayTest()
    {
        // The way back is blocked everywhere, so he goes to the side, to the wall. There he has to stop
        var fight = new TestFight();
        fight.Start((Skrinn1, 0), (Skrinn1, 1), (Skrinn1, 2), (Skrinn1, 3), (Skrinn1, 8));
        foreach (int tile in new[] { 0, 1, 2, 3 })
            fight.Change(tile, x => x.Combat.Conditions = PlayerConditions.Paralysed);
        fight.Change(8, x => (x.Morale, x.Attributes.Speed.Current) = (0, 90));
        fight.Round();
        Assert.Equal([7, 6], Assert.Single(fight.Shown.OfType<CombatWalkEvent>()).Waypoints);
    }

    [GameDataFact] // M8, F3, F4
    public void AnotherWeaponFromTheBackpackTest()
    {
        foreach (bool original in new[] { false, true })
        {
            var fight = new TestFight();
            if (original)
                fight.UseOriginalFaults();
            fight.Start((Bandit1, 0));
            fight.Change(0, x =>
            {
                x.Skills.RangedCombat.Current = 100;
                x.Inventory.RightHand.Set(Base.Item.Sword, 1);
                x.Inventory.Slots[2].Set(Base.Item.Bow, 1);
                x.Inventory.Slots[4].Set(Base.Item.Arrow, 5);
            });
            fight.Dice.Tactics.Enqueue(8);
            fight.Round();
            Assert.Single(fight.Shown.OfType<CombatShotEvent>());
            var things = fight.Monster(0).Sheet.Inventory;
            Assert.Equal(original ? ItemId.None : Base.Item.Bow, things.RightHand.Item);
            Assert.DoesNotContain(things.EnumerateAll(), x => x.Item == Base.Item.Sword); // He dropped it
            Assert.Equal(original ? 4 : 4, things.EnumerateAll().Where(x => x.Item == Base.Item.Arrow).Sum(x => x.Amount));
        }
    }

    // ------------------------------------------------------------------ out of control

    [GameDataFact] // C2, R3
    public void PanicTest()
    {
        var fight = new TestFight("Drirr");
        fight.Place("Tom", 18);
        fight.Place("Drirr", 29);
        fight.Start((Skrinn1, 0));
        fight.Change(0, x => x.Combat.BaseAttack = 0);
        fight.Set(PlayerCondition.Panicking, "Drirr", "Tom");
        fight.Give("Tom", CombatAction.Move, 19);
        fight.Round();
        Assert.Equal((24, -1), (fight.TileOf("Tom"), fight.TileOf("Drirr")));
        Assert.Equal(PlayerConditions.Fleeing | PlayerConditions.Panicking, fight.Conditions("Drirr"));

        fight.Give("Tom", CombatAction.Move, 25); // He doesn't listen
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);
    }

    [GameDataFact] // C3
    public void MadnessTest()
    {
        var fight = new TestFight("Drirr", "Sira");
        fight.Place("Tom", 18);
        fight.Place("Drirr", 19);
        fight.Place("Sira", 29);
        fight.Change("Drirr", x => x.Skills.CloseCombat.Current = 100);
        fight.Start((Skrinn1, 0));
        fight.Change(0, x => x.Combat.BaseAttack = 0);
        fight.Set(PlayerCondition.Insane, "Drirr");
        fight.Round(); // The first number is 0: attack, and the first one he finds is Tom
        Assert.Equal(90, fight.LifePoints("Tom"));

        fight.Dice.Other = 4; // Walk, to the last free square
        fight.Round();
        Assert.Equal(90, fight.LifePoints("Tom"));
        Assert.Equal(26, fight.TileOf("Drirr"));
    }

    [GameDataFact] // F2
    public void WhoeverIsCuredListensAgainTest()
    {
        foreach (bool original in new[] { false, true })
        {
            var fight = new TestFight("Drirr");
            fight.Place("Drirr", 29);
            if (original)
                fight.UseOriginalFaults();
            fight.Start((Skrinn1, 0));
            fight.Change(0, x => x.Combat.BaseAttack = 0);
            fight.Set(PlayerCondition.Insane, "Tom");
            fight.Round();
            fight.Change("Tom", x => x.Combat.Conditions = 0);
            fight.Round();
            fight.Give("Tom", CombatAction.Move, 20);
            Assert.Equal(original ? CombatAction.None : CombatAction.Move, fight.Order("Tom").Action);
        }
    }

    [GameDataFact] // C6
    public void EffectsEndWithTheRoundTest()
    {
        var fight = Duel(Magician1);
        fight.Change(12, x =>
        {
            x.Magic.KnownSpells.Clear();
            x.Magic.KnownSpells.Add(Base.Spell.FrostSplinter);
            x.Magic.SpellStrengths[Base.Spell.FrostSplinter] = 5000;
            (x.Magic.SpellPoints.Current, x.Attributes.Speed.Current, x.UnkownC) = (14, 50, 1); // Otherwise he would go back
        });
        fight.Dice.Tactics.Enqueue(0);
        fight.Round(); // Frozen for two rounds, this one is the first
        Assert.Equal(PlayerConditions.Paralysed, fight.Battle.GetConditions(fight.Member("Tom")));
        fight.Give("Tom", CombatAction.Melee, 12);
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);
        Assert.Single(fight.Round()); // It is over, and says so
        Assert.Equal(PlayerConditions.None, fight.Battle.GetConditions(fight.Member("Tom")));
    }

    // ------------------------------------------------------------------ traps

    [GameDataFact] // T1 to T4
    public void TrapsTest()
    {
        foreach (bool stays in new[] { false, true })
        {
            var fight = new TestFight("Sira");
            fight.Place("Sira", 24);
            fight.Change("Sira", x =>
            {
                (x.Magic.SpellPoints.Current, x.Magic.SpellPoints.Max) = (100, 100);
                x.Magic.SpellStrengths[Base.Spell.ThornTrap] = 10000;
                x.Magic.SpellStrengths[Base.Spell.LightningTrap] = 10000;
                x.Inventory.Slots[0].Set(Base.Item.TriifalaiSeed, 1);
            });
            fight.Start((Skrinn1, 0));
            fight.Change(0, x => (x.Combat.BaseAttack, x.Attributes.MagicResistance.Current) = (0, 50));

            // Cast before the traps go off (speed 60) under somebody who is already standing there
            fight.Change("Sira", x => (x.Attributes.Speed.Current, x.Attributes.MagicTalent.Current) = (60, 0));
            fight.Give("Sira", CombatAction.CastSpell, 0, stays ? Base.Spell.LightningTrap : Base.Spell.ThornTrap);
            fight.Round();
            int damage = (100 - 50) * (stays ? 30 : 24) / 100;
            Assert.Equal([damage], fight.Damages);
            Assert.Equal(stays, fight.Battle.HasTrap(0));

            fight.Give("Sira", CombatAction.None);
            fight.Round();
            Assert.Equal(stays ? [damage] : [], fight.Damages);
        }
    }
}
