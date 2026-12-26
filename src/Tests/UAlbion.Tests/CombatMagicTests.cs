using System;
using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using Xunit;
using static UAlbion.Base.MonsterSheet;

namespace UAlbion.Tests;

// What is special about single spells. The effect of each of them is in SpellTableTests. Short names like A1 beside the tests number
// the rules of the original.
[Collection(GameDataCollection.Name)]
public class CombatMagicTests
{
    /// <summary>Tom, who isn't good at anything, and a monster in front of him that doesn't do anything</summary>
    static TestFight Duel(params string[] others)
    {
        var fight = new TestFight(others);
        fight.Change("Tom", x => x.Attributes.Speed.Current = 90);
        fight.Start((Skrinn1, 0));
        fight.Change(0, x =>
        {
            x.Magic.KnownSpells.Clear();
            x.Combat.BaseAttack = 0;
            (x.Combat.LifePoints.Current, x.Combat.LifePoints.Max) = (200, 200);
        });
        return fight;
    }

    static int RoundsLeft(TestFight fight, string name, CombatEffect effect) => fight.Battle.GetRoundsLeft(fight.Member(name), effect);
    static bool Is(TestFight fight, int tile, PlayerConditions condition) => (fight.Battle.GetConditions(fight.Monster(tile)) & condition) != 0;

    [GameDataFact] // D1 to D3
    public void BlindnessEndsTest()
    {
        var fight = Duel();
        fight.Cast("Tom", Base.Spell.BlindingSpark, 25, 0); // Two rounds and the one it begins in
        Assert.True(Is(fight, 0, PlayerConditions.Blind));
        fight.Round();
        Assert.True(Is(fight, 0, PlayerConditions.Blind));
        Assert.Single(fight.Round());
        Assert.False(Is(fight, 0, PlayerConditions.Blind));

        // The second one only counts anew
        fight.Cast("Tom", Base.Spell.BlindingSpark, 100, 0);
        Assert.Equal(10, fight.Battle.GetRoundsLeft(fight.Monster(0), CombatEffect.Dazzled));
        fight.Cast("Tom", Base.Spell.BlindingSpark, 25, 0);
        Assert.Equal(2, fight.Battle.GetRoundsLeft(fight.Monster(0), CombatEffect.Dazzled));
    }

    [GameDataTheory] // D3, D4
    [InlineData(false, (PlayerConditions)0)]
    [InlineData(true, (PlayerConditions)0)]
    [InlineData(false, PlayerConditions.Blind)]
    [InlineData(true, PlayerConditions.Blind)]
    public void WhoeverWasBlindBeforeStaysBlindTest(bool original, PlayerConditions before)
    {
        var fight = new TestFight("Drirr");
        if (original)
            fight.UseOriginalFaults();
        fight.Change("Tom", x => x.Combat.Conditions = before);
        fight.Start((Magician1, 0));
        fight.Change(0, x =>
        {
            x.Magic.KnownSpells.Clear();
            x.Magic.KnownSpells.Add(Base.Spell.BlindingStorm);
            x.Magic.SpellStrengths[Base.Spell.BlindingStorm] = 10000;
            (x.Magic.SpellPoints.Current, x.UnkownC) = (12, 1); // Otherwise he would go back
        });
        fight.Dice.Tactics.Enqueue(0);
        fight.Round();
        Assert.Equal(10, RoundsLeft(fight, "Tom", CombatEffect.Dazzled));
        Assert.NotEqual(0, (int)(fight.Battle.GetConditions(fight.Member("Drirr")) & PlayerConditions.Blind));
        fight.Do(new CombatDamageEvent(0, 1000));
        fight.CloseTexts();
        Assert.True(fight.IsOver);
        Assert.Equal(original ? 0 : before, fight.Conditions("Tom"));
        Assert.Equal((PlayerConditions)0, fight.Conditions("Drirr"));
    }

    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void RageTest(bool original)
    {
        var fight = new TestFight("Drirr");
        if (original)
            fight.UseOriginalFaults();
        fight.Change("Drirr", x => (x.Attributes.Strength.Current, x.Skills.CloseCombat.Current, x.Combat.BaseAttack) = (51, 43, 10));
        fight.Change("Tom", x => x.Attributes.Speed.Current = 90);
        fight.Start((Skrinn1, 0));
        fight.Change(0, x => (x.Magic.SpellClasses, x.Combat.BaseAttack) = (0, 0));
        fight.Cast("Tom", Base.Spell.Berserk, 15, 19);
        Assert.Equal(75, fight.LifePoints("Drirr"));
        fight.Cast("Tom", Base.Spell.Berserk, 15, 19);
        Assert.Equal(75, fight.LifePoints("Drirr")); // D2
        Assert.Equal(1, RoundsLeft(fight, "Drirr", CombatEffect.Berserk));

        // His skill is 43 + 21, his strength gives him 3 points instead of 2, and he strikes with 15 instead of 10
        fight.Dice.Percent.Enqueue(63); // Hits below 64
        fight.Give("Drirr", CombatAction.Melee, 0);
        fight.Place("Drirr", 19);
        fight.Round();
        Assert.Equal(0, RoundsLeft(fight, "Drirr", CombatEffect.Berserk));
        var sheet = fight.Sheet("Drirr");
        Assert.Equal(original ? (50, 42, 10) : (51, 43, 10), (sheet.Attributes.Strength.Current, sheet.Skills.CloseCombat.Current, sheet.Combat.BaseAttack));
    }

    [GameDataFact] // G10
    public void MonstersOfTheWrongKindTest()
    {
        foreach (var (spell, only) in new[] { (Base.Spell.FrostSplinter, false), (Base.Spell.KamulosGaze, false), (Base.Spell.GoddessWrath, false), (Base.Spell.BanishDemon, true) })
        {
            var fight = Duel();
            fight.Change(0, x => x.UnknownE = (byte)(only ? 0xBB : 0x80));
            fight.Cast("Tom", spell, 100, 0);
            Assert.Equal((200, 0), (fight.LifePoints(0), fight.Battle.GetRoundsLeft(fight.Monster(0), CombatEffect.Frozen)));
            Assert.Null(fight.Result);
        }

        var second = Duel();
        second.Change(0, x => x.UnknownE = 0x80);
        second.Cast("Tom", Base.Spell.Fireball, 100, 0);
        Assert.Equal(178, second.LifePoints(0));
    }

    [GameDataFact] // G3, G5, G6
    public void AResistedSpellIsPaidForAndPractisedTest()
    {
        foreach (var spell in new[] { Base.Spell.StealLife, Base.Spell.StealMagic, Base.Spell.ThornSnare, Base.Spell.Boasting, Base.Spell.Fireball, Base.Spell.Teleporter, Base.Spell.KamulosGaze })
        {
            var fight = Duel();
            fight.Change("Tom", x => x.Attributes.MagicTalent.Current = 7);
            fight.Change(0, x => (x.Attributes.MagicResistance.Current, x.Magic.SpellPoints.Current, x.Magic.SpellPoints.Max) = (50, 9, 9));
            fight.Cast("Tom", spell, 50, 0, 3);
            var monster = fight.Monster(0).Sheet;
            Assert.Equal((200, 9, 101, 0), (monster.Combat.LifePoints.Current, monster.Magic.SpellPoints.Current, monster.Morale, (int)monster.Combat.Conditions));
            Assert.Equal((100, 5028), (fight.LifePoints("Tom"), fight.Sheet("Tom").Magic.SpellStrengths[spell]));
            Assert.Equal(1000 - fight.Game.Assets.LoadSpell(spell).Cost, fight.Sheet("Tom").Magic.SpellPoints.Current);
        }

        // The only attack that nobody can resist
        var second = Duel();
        second.Change(0, x => x.Attributes.MagicResistance.Current = 99);
        second.Cast("Tom", Base.Spell.LightningStrike, 100, 0);
        Assert.Equal(200 - 33, second.LifePoints(0));
    }

    [GameDataFact]
    public void MonstersWithoutCourageRunAwayTest()
    {
        var fight = Duel();
        fight.Change(0, x => (x.Morale, x.Combat.LifePoints.Current) = (60, 100)); // He has lost less than 60 % of his life
        fight.Round();
        var monster = fight.Monster(0);
        Assert.Empty(fight.Shown.OfType<CombatFleeEvent>());
        fight.Cast("Tom", Base.Spell.Boasting, 100, 0); // But now he can only stand 25 %
        Assert.Equal((25, 0), (monster.Sheet.Morale, (int)monster.Sheet.Combat.Conditions));
        fight.Round();
        Assert.Single(fight.Shown.OfType<CombatFleeEvent>());
    }

    [GameDataFact]
    public void BlinkTest()
    {
        var fight = Duel("Drirr");
        fight.Cast("Tom", Base.Spell.Teleporter, 50, 0, 17);
        Assert.NotNull(fight.Monster(17));
        Assert.Equal(new CombatBlinkEvent(0, 17), Assert.Single(fight.Shown.OfType<CombatBlinkEvent>()));

        fight.Cast("Tom", Base.Spell.Teleporter, 50, 19, 29); // Drirr
        Assert.Equal(29, fight.TileOf("Drirr"));
        fight.Cast("Tom", Base.Spell.Teleporter, 50, 29, 18); // Tom is there
        Assert.Equal(29, fight.TileOf("Drirr"));
        fight.Change(17, x => x.Combat.Conditions = PlayerConditions.Paralysed);
        fight.Cast("Tom", Base.Spell.Teleporter, 50, 17, 2);
        Assert.NotNull(fight.Monster(17));
    }

    [GameDataFact]
    public void SomebodyElseWasFasterTest()
    {
        var fight = Duel("Drirr", "Sira");
        fight.Change("Tom", x => x.Magic.SpellPoints.Current = 100);
        fight.Change("Sira", x => x.Attributes.Speed.Current = 99);
        fight.Place("Sira", 26);
        fight.Do(new QueueCombatActionEvent(fight.Sheet("Tom").Id, CombatAction.CastSpell, 19, Base.Spell.Teleporter, Destination: 25));
        fight.Give("Sira", CombatAction.Move, 25);
        fight.Round();
        Assert.Equal((25, 19), (fight.TileOf("Sira"), fight.TileOf("Drirr")));
    }

    [GameDataFact]
    public void TheGoddessChoosesTest()
    {
        var fight = new TestFight();
        fight.Change("Tom", x => x.Attributes.Speed.Current = 90);
        fight.Start((Skrinn1, 0), (Skrinn1, 1), (Skrinn1, 2), (Skrinn1, 3), (Skrinn1, 4));
        for (int i = 0; i < 5; i++)
            fight.Change(i, x => (x.Combat.BaseAttack, x.Magic.SpellClasses) = (0, 0));
        fight.Cast("Tom", Base.Spell.GoddessWrath, 39); // 1.95 of five
        Assert.Equal(4, Enumerable.Range(0, 30).Count(x => fight.Monster(x) != null));
        Assert.Single(fight.Shown.OfType<CombatDestroyedEvent>());
        Assert.Contains(5, fight.Dice.Asked);
    }

    [GameDataFact] // G13
    public void HealingInAFightTest()
    {
        var fight = Duel("Drirr");
        fight.Change("Drirr", x => x.Combat.LifePoints.Current = 90);
        fight.Cast("Tom", Base.Spell.HealingDC, 50, 19);
        Assert.Equal(100, fight.LifePoints("Drirr"));
        Assert.Equal(new LifePointsChangedEvent(Base.PartyMember.Drirr, 30), Assert.Single(fight.Shown.OfType<LifePointsChangedEvent>())); // P1

        fight.Change("Drirr", x => x.Attributes.Speed.Current = 99);
        fight.Give("Drirr", CombatAction.Move, 25);
        var texts = fight.Cast("Tom", Base.Spell.HealingDC, 50, 19); // Nobody is there any more. All one can read is that he casts it
        Assert.Equal(25, fight.TileOf("Drirr"));
        Assert.Equal(100, fight.LifePoints("Drirr"));
        Assert.Empty(fight.Shown.OfType<LifePointsChangedEvent>());
        Assert.Equal(2, texts.Count); // That Drirr moves is the other one
    }

    [GameDataFact] // G7
    public void ThingsThatCastTest()
    {
        var fight = Duel();
        fight.Change("Tom", x =>
        {
            x.Attributes.MagicTalent.Current = 50;
            x.Inventory.Slots[0].Set(Base.Item.FireRing, 1, 0, 2);
        });
        var item = fight.Game.Assets.LoadItem(Base.Item.FireRing);
        fight.Give("Tom", CombatAction.UseItem, 0, item.Spell, Base.Item.FireRing);
        fight.Round();
        var sheet = fight.Sheet("Tom");
        Assert.True(fight.LifePoints(0) < 200);
        Assert.Equal(1, sheet.Inventory.Slots[0].Charges);
        Assert.False(sheet.Magic.SpellStrengths.TryGetValue(item.Spell, out var strength) && strength > 0); // No practice
        Assert.Equal(100, fight.LifePoints("Tom"));
    }

    /// <summary>Two rings with different charges: the one that was chosen is used, and when it is empty the other one</summary>
    [GameDataFact]
    public void TheThingThatWasChosenIsUsed()
    {
        var fight = Duel();
        fight.Change("Tom", x =>
        {
            x.Inventory.Slots[0].Set(Base.Item.FireRing, 1, 0, 5);
            x.Inventory.Slots[3].Set(Base.Item.FireRing, 1, 0, 1);
        });
        var spell = fight.Game.Assets.LoadItem(Base.Item.FireRing).Spell;
        fight.Do(new BeginCombatTargetPickEvent(Base.PartySheet.Tom, CombatAction.UseItem, spell, Base.Item.FireRing, (ItemSlotId)3));
        fight.Do(new CombatTilePickedEvent(0));
        Assert.Equal((ItemSlotId)3, fight.Order("Tom").Slot);
        (int, int) charges() => (fight.Sheet("Tom").Inventory.Slots[0].Charges, fight.Sheet("Tom").Inventory.Slots[3].Charges);
        fight.Round();
        Assert.Equal((5, 0), charges());
        fight.Round();
        Assert.Equal((4, 0), charges());
    }

    /// <summary>The branch of the thorns bends to the left, comes back and goes a bit to the right. The pictures themselves say how far</summary>
    [GameDataFact]
    public void TheRootOfTheBranchIsMeasuredTest()
    {
        var branch = new HeadlessGame().Assets.LoadTexture((SpriteId)Base.CombatGfx.ThornSwipe);
        var roots = Enumerable.Range(0, branch.Regions.Count).Select(x => PictureRoot.Find(branch, x)).ToList();
        Assert.InRange(roots[0], -2, 2);
        Assert.InRange(roots.Min(), -35, -25);
        Assert.InRange(roots.Max(), 8, 18);
        Assert.True(roots.IndexOf(roots.Min()) < roots.IndexOf(roots.Max()));
        Assert.InRange(roots[^1], -2, 2);
    }

    /// <summary>14 points are missing, each costs two life points without any stamina</summary>
    [GameDataTheory] // G5
    [InlineData(28, true)]
    [InlineData(27, false)]
    public void TheLastPointOfLifeTest(int life, bool isPossible)
    {
        var fight = Duel("Drirr");
        fight.Change("Tom", x =>
        {
            (x.Combat.LifePoints.Current, x.Magic.SpellPoints.Current) = ((ushort)life, 0);
            x.Magic.SpellStrengths[Base.Spell.ThornSnare] = 5000;
        });
        fight.Do(new QueueCombatActionEvent(fight.Sheet("Tom").Id, CombatAction.CastSpell, 0, Base.Spell.FrostSplinter));
        fight.Round();
        Assert.Equal(isPossible ? 0 : life, fight.LifePoints("Tom"));
        Assert.Equal(isPossible ? PlayerConditions.Unconscious : 0, fight.Conditions("Tom"));
        Assert.Equal(isPossible, fight.LifePoints(0) < 200); // The spell still works
        Assert.Equal(isPossible ? 1 : 0, fight.Texts.Count(x => x.Contains("unconscious", StringComparison.Ordinal)));
    }

    /// <summary>He is told to be unconscious before his own spell wakes him up again, and for the scripts nobody has fallen.</summary>
    [GameDataFact]
    public void HealingWithTheLastPointOfLifeTest()
    {
        var fight = Duel("Drirr");
        int fallen = 0;
        fight.Game.Exchange.Attach(new Api.Eventing.AdHocComponent("falls", x => x.On<TriggerChainEvent>(e => fallen += e.Action?.Type == ActionType.CombatantDies ? 1 : 0)));
        fight.Change("Drirr", x =>
        {
            (x.Combat.LifePoints.Current, x.Magic.SpellPoints.Current) = (40, 0); // Healing costs 20 points
            x.Magic.SpellStrengths[Base.Spell.HealingDC] = 5000;
        });
        int before = fight.Texts.Count;
        fight.Do(new QueueCombatActionEvent(fight.Sheet("Drirr").Id, CombatAction.CastSpell, fight.TileOf("Drirr"), Base.Spell.HealingDC));
        fight.Round();
        var texts = fight.Texts.Skip(before).ToList();
        Assert.Equal(1, texts.FindIndex(x => x.Contains("unconscious", StringComparison.Ordinal))); // He casts it, he falls, and it was for magic
        Assert.Equal(3, texts.Count);
        Assert.Equal((30, (PlayerConditions)0), (fight.LifePoints("Drirr"), fight.Conditions("Drirr")));
        Assert.Equal(0, fallen);

        fight.Give("Drirr", CombatAction.None);
        fight.Do(new CombatDamageEvent(fight.TileOf("Drirr"), 1000));
        fight.Round();
        Assert.Equal(1, fallen);
    }

    [GameDataTheory] // G7
    [InlineData(255, 255)]
    [InlineData(254, 253)]
    [InlineData(1, 0)]
    public void EndlessThingsTest(byte charges, byte left)
    {
        var fight = Duel();
        fight.Change("Tom", x => x.Inventory.Slots[0].Set(Base.Item.FireRing, 1, 0, charges));
        fight.Give("Tom", CombatAction.UseItem, 0, fight.Game.Assets.LoadItem(Base.Item.FireRing).Spell, Base.Item.FireRing);
        fight.Round();
        Assert.True(fight.LifePoints(0) < 200);
        Assert.Equal(left, fight.Sheet("Tom").Inventory.Slots[0].Charges);
    }
}
