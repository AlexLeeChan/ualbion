using System;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// Inns, healers, trainers, teachers and so on. The services have the numbers of the original data: type, three texts,
/// value, price, merchant. All prices are in tenths of a gold piece.
/// </summary>
[Collection(GameDataCollection.Name)]
public class ServiceTests
{
    const int Yes = 1;
    const int No = 2;
    const int Cancel = 0;

    // ------------------------------------------------------------------ paying

    [GameDataFact]
    public void PriceIsPaidTogetherTest()
    {
        var player = new ServicePlayer("Drirr", "Sira");
        player.SetGold(("Tom", 100), ("Drirr", 50), ("Sira", 30));
        Assert.True(player.Visit("OrderFood 255 255 255 0 5 1", 9, Yes));
        Assert.Contains("4.5", Assert.Single(player.Questions));
        Assert.Equal([85, 35, 15], new[] { "Tom", "Drirr", "Sira" }.Select(player.Gold));
    }

    [GameDataFact]
    public void RichFriendsPayForThePoorTest()
    {
        var player = new ServicePlayer("Drirr", "Sira");
        player.SetGold(("Tom", 100), ("Drirr", 3), ("Sira", 5));
        player.Visit("OrderFood 255 255 255 0 5 1", 9, Yes);
        Assert.Equal([63, 0, 0], new[] { "Tom", "Drirr", "Sira" }.Select(player.Gold));

        player.UseOriginalFaults();
        player.SetGold(("Tom", 100), ("Drirr", 3), ("Sira", 5));
        player.Visit("OrderFood 255 255 255 0 5 1", 9, Yes);
        Assert.Equal([85, 0, 0], new[] { "Tom", "Drirr", "Sira" }.Select(player.Gold)); // 22 coins short, nobody notices
    }

    [GameDataFact]
    public void NothingHappensWithoutConsentTest()
    {
        var player = new ServicePlayer("Drirr");
        player.SetGold(("Tom", 100), ("Drirr", 0));
        int food = player.Food("Tom");
        Assert.False(player.Visit("OrderFood 255 255 255 0 5 1", 9, No));
        Assert.False(player.Visit("OrderFood 255 255 255 0 5 1", 0));
        Assert.Empty(player.Questions);
        Assert.Empty(player.Messages);
        Assert.Equal(100, player.Gold("Tom"));
        Assert.Equal(food, player.Food("Tom"));
    }

    [GameDataFact]
    public void OwnTextsAreUsedTest()
    {
        // The trainer of the hunter clan in Jirinaar has his own question with own words for the answers
        var texts = ((MapId)Base.Map.JirinaarCombatTrainer).ToMapText();
        var player = new ServicePlayer();
        player.SetGold(("Tom", 1000));
        player.Game.Do("change PartyMember.Tom TrainingPoints SetAmount 10");
        Assert.True(player.Visit("LearnCloseCombat 255 156 163 0 25 0", texts, 3, Yes));
        Assert.Contains(":156", Assert.Single(player.Questions));

        var own = player.Game.Exchange.Resolve<UAlbion.Game.Text.ITextFormatter>().Format(new StringId(texts, 163));
        Assert.Equal(ConversationPlayer.Letters(string.Concat(own.GetBlocks().Select(x => x.Text))), Assert.Single(player.Messages));
        Assert.Equal(75, player.Game.Exchange.Resolve<UAlbion.Game.IPlaceActionManager>().LastPrice); // For the text
    }

    [GameDataFact]
    public void TextZeroIsATextTest()
    {
        // Torko looks at things for next to nothing: place_action AskOpinion 0 0 0 0 1 1
        var texts = ((EventSetId)Base.EventSet.Torko).ToEventText();
        var player = new ServicePlayer();
        player.SetGold(("Tom", 1000));
        player.Give("Tom", Base.Item.IskaiLance); // Behind the overall and the shoes
        Assert.True(player.Visit("AskOpinion 0 0 0 0 1 1", texts, 3, Yes));
        Assert.EndsWith(":0", Assert.Single(player.Questions));
        Assert.NotEqual(["Shop_TheItemHasBeenExaminedInformationIsNowAvailable"], player.Messages);
    }

    [GameDataFact]
    public void ThePriceCanBePartOfATextTest()
    {
        var player = new ServicePlayer();
        player.SetGold(("Tom", 1000));
        player.Visit("OrderFood 255 255 255 0 5 1", 9, Yes);
        var text = player.Game.Exchange.Resolve<UAlbion.Game.Text.ITextFormatter>().Format("{PRIC}");
        Assert.Equal("4.5", string.Concat(text.GetBlocks().Select(x => x.Text)));
    }

    // ------------------------------------------------------------------ inns

    [GameDataFact]
    public void InnkeepersCountHeadsTest()
    {
        var player = new ServicePlayer(Base.Map.MinersGuild, "Drirr", "Sira");
        player.SetGold(("Tom", 100), ("Drirr", 100), ("Sira", 100));
        Assert.True(player.Visit("SleepInRoom 255 255 255 75 9 0", Yes));
        Assert.Contains("2.7", Assert.Single(player.Questions));
        Assert.Equal([91, 91, 91], new[] { "Tom", "Drirr", "Sira" }.Select(player.Gold));

        player.SetLife("Sira", 0); // Those who are unconscious are free
        Assert.True(player.Visit("SleepInRoom 255 255 255 75 9 0", Yes));
        Assert.Contains("1.8", Assert.Single(player.Questions));
    }

    [GameDataFact]
    public void ANightAtAnInnTest()
    {
        var player = new ServicePlayer(Base.Map.MinersGuild, "Drirr", "Sira");
        player.SetGold(("Tom", 100), ("Drirr", 0), ("Sira", 0));
        player.SetLife("Tom", 1);
        player.SetLife("Drirr", 20);
        player.SetLife("Sira", 0);
        player.Game.Do("change PartyMember.Sira Mana SetAmount 0");
        int[] food = [player.Food("Tom"), player.Food("Drirr"), player.Food("Sira")];
        var time = player.Game.State.Time;

        Assert.True(player.Visit("SleepInRoom 255 255 255 75 9 0", Yes));
        Assert.Equal(["Shop_LeaderAndHisCompanionsAreLedToTheirRoomsWhereTheySpendAPeacefulNight", "Rest_ThePartyRestsForEightHours"], player.Messages);
        Assert.Equal(12, player.Life("Tom")); // 1 + 75 % of 12 + 32 / 15
        Assert.Equal(20, player.Life("Drirr")); // Not more than the maximum
        Assert.Equal(13, player.Life("Sira")); // 75 % of 16 + 25 / 15
        Assert.Equal(16, player["Sira"].Magic.SpellPoints.Current); // 75 % of 16 + 85 / 15, up to 16
        Assert.Equal(PlayerConditions.None, player["Sira"].Combat.Conditions); // She woke up
        Assert.Equal(food, new[] { player.Food("Tom"), player.Food("Drirr"), player.Food("Sira") }); // Breakfast is included
        Assert.Equal(time.AddHours(8), player.Game.State.Time);
        Assert.Equal(0, player.Game.State.HoursSinceResting);
    }

    [GameDataFact]
    public void LateGuestsSleepUntilDawnTest()
    {
        var player = new ServicePlayer(Base.Map.MinersGuild);
        player.SetGold(("Tom", 100));
        player.Game.Do("modify_hours SetAmount 21");
        var day = player.Game.State.Time.Date;
        player.Visit("SleepInRoom 255 255 255 100 11 0", Yes);
        Assert.Contains("Rest_ThePartyRestsTillDawn", player.Messages);
        Assert.Equal(day.AddDays(1).AddHours(7), player.Game.State.Time);
    }

    [GameDataFact]
    public void NobodySleepsForFreeTest()
    {
        var player = new ServicePlayer(Base.Map.MinersGuild, "Drirr");
        player.SetGold(("Tom", 17), ("Drirr", 0));
        player.SetLife("Tom", 1);
        var time = player.Game.State.Time;
        Assert.False(player.Visit("SleepInRoom 255 255 255 75 9 0")); // 18
        Assert.Equal(["Shop_ThePartyDoesNotHaveEnoughGold"], player.Messages);
        Assert.Empty(player.Questions);

        player.SetGold(("Tom", 18));
        Assert.False(player.Visit("SleepInRoom 255 255 255 75 9 0", No));
        Assert.Equal(18, player.Gold("Tom"));
        Assert.Equal(1, player.Life("Tom"));
        Assert.Equal(time, player.Game.State.Time);
    }

    [GameDataFact]
    public void IllnessCostsAPointEveryNightTest()
    {
        var player = new ServicePlayer(Base.Map.MinersGuild, "Drirr");
        player.SetGold(("Tom", 1000));
        player.Afflict("Tom", PlayerCondition.Ill);
        player.Afflict("Tom", PlayerCondition.Exhausted); // The loss isn't undone when the exhaustion ends
        int[] Values(string name) => [.. player.Sheet(name).Attributes.Enumerate().Select(x => (int)(x.Backup > 0 ? x.Backup : x.Current))];
        var before = Values("Tom");
        var healthy = Values("Drirr");

        // Some of his values are 0 already. Which one it is every night is up to chance, so five nights may cost him nothing
        for (int i = 0; i < 5 || i < 100 && Values("Tom").Sum() == before.Sum(); i++)
        {
            int sum = Values("Tom").Sum();
            bool canLose = Values("Tom").All(x => x > 0);
            player.Visit("SleepInRoom 255 255 255 75 9 0", Yes);
            Assert.Contains("Misc_XIsSickAndHeFeelsHisBodyBeingPermanentlyDamaged", player.Messages);
            Assert.InRange(sum - Values("Tom").Sum(), canLose ? 1 : 0, 1);
        }

        Assert.True(Values("Tom").Sum() < before.Sum());
        Assert.Equal(healthy, Values("Drirr"));
    }

    // ------------------------------------------------------------------ healers

    [GameDataFact]
    public void HealerSellsLifePointsTest()
    {
        var player = new ServicePlayer("Drirr");
        player.SetGold(("Tom", 100), ("Drirr", 0));
        player.SetLife("Tom", 5);

        // Drirr doesn't need it, the window stays
        Assert.True(player.Visit("Heal 255 255 255 0 2 0", 2, 1, 4, Yes));
        Assert.Equal(["Drirr"], player.Refused);
        Assert.Equal([player.Text(Base.SystemText.Shop_ThisPersonDoesntNeedHealing)], player.Hints);
        Assert.Equal([7], player.Offers);
        Assert.Contains("0.8", Assert.Single(player.Questions));
        Assert.Equal(["Shop_XsLifePointsHaveBeenRestored"], player.Messages);
        Assert.Equal(9, player.Life("Tom"));
        Assert.Equal(92, player.Gold("Tom"));

        foreach (int[] answers in new int[][] { [Cancel], [1, 0], [1, 2, No] })
            Assert.False(player.Visit("Heal 255 255 255 0 2 0", answers));
        Assert.Equal(9, player.Life("Tom"));
        Assert.Equal(92, player.Gold("Tom"));
    }

    [GameDataFact]
    public void HealerTakesOnlyWhatThePartyHasTest()
    {
        var player = new ServicePlayer("Drirr");
        player.SetGold(("Tom", 5), ("Drirr", 0));
        player.SetLife("Tom", 1);
        player.Visit("Heal 255 255 255 0 2 0", 1, Cancel);
        Assert.Equal([2], player.Offers);

        player.SetGold(("Tom", 1));
        Assert.False(player.Visit("Heal 255 255 255 0 2 0", 1));
        Assert.Equal(["Shop_ThePartyDoesNotHaveEnoughGold"], player.Messages);

        Assert.True(player.Visit("Heal 255 255 255 0 0 1", 1, 11)); // Makaio helps for free if one has done him a favour
        Assert.Empty(player.Questions);
        Assert.Equal(12, player.Life("Tom"));

        Assert.False(player.Visit("Heal 255 255 255 0 2 0"));
        Assert.Equal(["Shop_NoOneInThisPartyNeedsHealing"], player.Messages);
    }

    [GameDataFact]
    public void EquipmentLiftsTheMaximumTest()
    {
        var player = new ServicePlayer();
        player.SetGold(("Tom", 100));
        player.Wear("Tom", ItemSlotId.RightHand, Base.Item.DanusLight); // + 10
        Assert.True(player.Visit("Heal 255 255 255 0 2 0", 1, 10, Yes));
        Assert.Equal([10], player.Offers);
        Assert.Equal(22, player.Life("Tom"));
    }

    [GameDataFact]
    public void CursesLowerTheMaximumTest()
    {
        var player = new ServicePlayer();
        player.SetGold(("Tom", 100));
        player.Wear("Tom", ItemSlotId.RightHand, Base.Item.DanusLight, ItemSlotFlags.Cursed); // - 10
        Assert.Equal(2, player.Game.Party.Leader.Effective.Combat.LifePoints.Max); // Of 12
        player.SetLife("Tom", 1);
        Assert.True(player.Visit("Heal 255 255 255 0 2 0", 1, 1, Yes));
        Assert.Equal([1], player.Offers);
        Assert.Equal(2, player.Life("Tom"));

        // At least one is left, or he could never be healed again
        player.Wear("Tom", ItemSlotId.Neck, Base.Item.DanusLight, ItemSlotFlags.Cursed);
        Assert.Equal(1, player.Game.Party.Leader.Effective.Combat.LifePoints.Max);
        player.SetLife("Tom", 12);
        Assert.Equal(1, player.Life("Tom"));
        Assert.Equal(PlayerConditions.None, player["Tom"].Combat.Conditions);
    }

    /// <summary>All things of the original: a curse turns every bonus round. What a weapon or an armour hinders is the same.</summary>
    [GameDataFact]
    public void CursesTurnEveryBonusRoundTest()
    {
        var player = new ServicePlayer("Sira");
        var sheet = player.Sheet("Sira");
        foreach (var slot in sheet.Inventory.EnumerateBodyParts())
            slot.Clear();

        var (attributes, skills) = (sheet.Attributes, sheet.Skills);
        foreach (var x in new[]
        {
            attributes.Strength, attributes.Intelligence, attributes.Dexterity, attributes.Speed,
            attributes.Stamina, attributes.Luck, attributes.MagicResistance, attributes.MagicTalent,
            skills.CloseCombat, skills.RangedCombat, skills.CriticalChance, skills.LockPicking,
        })
        {
            x.Current = 300;
        }

        sheet.Combat.LifePoints.Max = 300;
        sheet.Magic.SpellPoints.Max = 300;

        int[] Values(ItemId item, ItemSlotFlags flags)
        {
            player.Wear("Sira", ItemSlotId.RightHand, item, flags);
            var x = player.Game.Party.StatusBarOrder[1].Effective;
            return
            [
                x.Combat.LifePoints.Max, x.Magic.SpellPoints.Max,
                x.Attributes.Strength.Current, x.Attributes.Intelligence.Current, x.Attributes.Dexterity.Current, x.Attributes.Speed.Current,
                x.Attributes.Stamina.Current, x.Attributes.Luck.Current, x.Attributes.MagicResistance.Current, x.Attributes.MagicTalent.Current,
                x.Skills.CloseCombat.Current, x.Skills.RangedCombat.Current, x.Skills.CriticalChance.Current, x.Skills.LockPicking.Current
            ];
        }

        int life = 0, spellPoints = 0, others = 0;
        foreach (var id in Enum.GetValues<Base.Item>())
        {
            var item = player.Data(id);
            if (item == null || item.LpMaxBonus + item.SpMaxBonus + item.AttributeBonus + item.SkillBonus == 0)
                continue;

            var normal = Values(id, 0);
            var cursed = Values(id, ItemSlotFlags.Cursed);
            var difference = normal.Zip(cursed, (x, y) => x - y).ToArray();
            Assert.Equal(2 * item.LpMaxBonus, difference[0]);
            Assert.Equal(2 * item.SpMaxBonus, difference[1]);
            Assert.Equal(300 + item.LpMaxBonus, normal[0]);
            Assert.Equal(2 * item.AttributeBonus, difference[2 + (int)item.AttributeType]);
            Assert.Equal(2 * item.SkillBonus, difference[10 + (int)item.SkillType]);
            Assert.Equal(2 * (item.LpMaxBonus + item.SpMaxBonus + item.AttributeBonus + item.SkillBonus), difference.Sum());

            life += item.LpMaxBonus;
            spellPoints += item.SpMaxBonus;
            others += item.AttributeBonus + item.SkillBonus;
        }

        Assert.True(life > 0 && spellPoints > 0 && others > 0);
    }

    [GameDataFact]
    public void HealerWakesTheUnconsciousTest()
    {
        var player = new ServicePlayer("Drirr");
        player.SetGold(("Tom", 100));
        player.SetLife("Drirr", 0);
        player.Visit("Heal 255 255 255 0 2 0", 2, 1, Yes);
        Assert.Equal(1, player.Life("Drirr"));
        Assert.Equal(PlayerConditions.None, player["Drirr"].Combat.Conditions);
    }

    [GameDataFact]
    public void EveryIllnessIsCuredForItsPriceTest()
    {
        var player = new ServicePlayer("Drirr");
        PlayerCondition[] all = [PlayerCondition.Poisoned, PlayerCondition.Ill, PlayerCondition.Intoxicated, PlayerCondition.Blind, PlayerCondition.Insane];
        int[] prices = [75, 150, 40, 100, 120];
        foreach (var condition in all)
            player.Afflict("Drirr", condition);
        player.Afflict("Drirr", PlayerCondition.Paralysed); // Not on the list

        for (int i = 0; i < all.Length; i++)
        {
            player.SetGold(("Tom", 1000), ("Drirr", 0));
            Assert.True(player.Visit("Cure 255 255 255 0 100 0", 1, 2, 1, Yes)); // Always the first one on the list
            Assert.Equal(["Tom"], player.Refused);
            Assert.Equal(all.Length - i, player.List.Count);
            Assert.Equal(1000 - prices[i], player.Gold("Tom") + player.Gold("Drirr"));
            Assert.Equal(["Shop_XIsHealed"], player.Messages);
            Assert.Equal((PlayerConditions)0, player["Drirr"].Combat.Conditions & all[i].ToFlag());
        }

        Assert.Equal(PlayerConditions.Paralysed, player["Drirr"].Combat.Conditions);
        Assert.False(player.Visit("Cure 255 255 255 0 100 0"));
        Assert.Equal(["Shop_NoOneInThisPartyNeedsHealing"], player.Messages);

        player.UseOriginalFaults(); // Drirr can be chosen, but then nothing happens
        Assert.False(player.Visit("Cure 255 255 255 0 100 0", 2));
        Assert.Empty(player.Messages);
        Assert.Empty(player.List);
    }

    [GameDataFact]
    public void CursedEquipmentIsDestroyedTest()
    {
        var player = new ServicePlayer("Drirr");
        player.SetGold(("Tom", 100), ("Drirr", 550));
        Assert.False(player.Visit("RemoveCurse 255 255 255 0 300 0"));
        Assert.Equal(["Shop_NoneOfYouCarriesAnyCursedItems"], player.Messages);

        player.Wear("Tom", ItemSlotId.Neck, Base.Item.PowerAmulet, ItemSlotFlags.Cursed);
        player.Wear("Tom", ItemSlotId.RightFinger, Base.Item.PowerAmulet);
        player.Wear("Drirr", ItemSlotId.Neck, Base.Item.PowerAmulet, ItemSlotFlags.Cursed);
        Assert.False(player.Visit("RemoveCurse 255 255 255 0 700 0", 2));
        Assert.Equal(["Shop_ThePartyDoesNotHaveEnoughGold"], player.Messages);

        Assert.True(player.Visit("RemoveCurse 255 255 255 0 300 0", 1, Yes));
        Assert.Equal(["Shop_XsCursedItemsHaveBeenRemoved"], player.Messages);
        Assert.True(player["Tom"].Inventory.Neck.Item.IsNone);
        Assert.False(player["Tom"].Inventory.RightFinger.Item.IsNone);
        Assert.False(player["Drirr"].Inventory.Neck.Item.IsNone); // Only one person at a time
        Assert.Equal(350, player.Gold("Tom") + player.Gold("Drirr"));

        player.Visit("RemoveCurse 255 255 255 0 300 0", 1, Cancel);
        Assert.Equal([player.Text(Base.SystemText.Shop_ThisPersonDoesNotCarryAnyCursedItems)], player.Hints);
    }

    // ------------------------------------------------------------------ trainers and teachers

    [GameDataFact]
    public void TrainerTeachesTheLeaderTest()
    {
        for (int skill = 0; skill < 4; skill++)
        {
            var player = new ServicePlayer("Drirr");
            player.SetGold(("Tom", 1000), ("Drirr", 0));
            player.Game.Do("change PartyMember.Tom TrainingPoints SetAmount 6");
            player.Game.Do("change PartyMember.Drirr TrainingPoints SetAmount 50");
            var before = player["Tom"].Skills.GetSkill((Skill)skill).Current;

            Assert.True(player.Visit($"LearnCloseCombat 255 255 255 {skill} 47 0", 5, Yes));
            Assert.Equal([6], player.Offers);
            Assert.Equal(["Shop_LeaderTakesIntensiveTraining"], player.Messages);
            Assert.Equal(before + 5, player["Tom"].Skills.GetSkill((Skill)skill).Current);
            Assert.Equal(1, player["Tom"].Combat.TrainingPoints);
            Assert.Equal(50, player["Drirr"].Combat.TrainingPoints);
            Assert.Equal(1000 - 235, player.Gold("Tom"));
        }
    }

    [GameDataFact]
    public void TrainerRefusesBeforeHeTakesMoneyTest()
    {
        var player = new ServicePlayer();
        player.SetGold(("Tom", 1000));
        player.Game.Do("change PartyMember.Tom TrainingPoints SetAmount 0");
        Assert.False(player.Visit("LearnCloseCombat 255 255 255 0 40 0"));
        Assert.Equal(["Shop_ThereAreNoTrainingPointsLeft"], player.Messages);

        player.Game.Do("change PartyMember.Tom TrainingPoints SetAmount 50");
        player.Game.Do("change_skill PartyMember.Tom Melee SetAmount 78"); // Of 80
        Assert.True(player.Visit("LearnCloseCombat 255 255 255 0 40 0", 2, Yes));
        Assert.Equal([2], player.Offers);
        Assert.False(player.Visit("LearnCloseCombat 255 255 255 0 40 0"));
        Assert.Equal(["Shop_ThereIsNothingICanTeachYouNow"], player.Messages);
        Assert.Equal(48, player["Tom"].Combat.TrainingPoints);
        Assert.Equal(920, player.Gold("Tom"));

        player.SetGold(("Tom", 39));
        Assert.False(player.Visit("LearnCloseCombat 255 255 255 1 40 0"));
        Assert.Equal(["Shop_ThePartyDoesNotHaveEnoughGold"], player.Messages);
    }

    [GameDataFact]
    public void TrainingWhileExhaustedCountsTest()
    {
        foreach (bool original in new[] { false, true })
        {
            var player = new ServicePlayer();
            if (original)
                player.UseOriginalFaults();
            player.SetGold(("Tom", 1000));
            player.Game.Do("change PartyMember.Tom TrainingPoints SetAmount 50");
            player.Afflict("Tom", PlayerCondition.Exhausted); // 35 of 80 -> 17
            player.Visit("LearnCloseCombat 255 255 255 0 1 0", 10, Yes);
            Assert.Equal([original ? 50 : 45], player.Offers);
            Assert.Equal(27, player["Tom"].Skills.CloseCombat.Current);

            player.Game.Do("change_status PartyMember.Tom Exhausted SetToMinimum");
            Assert.Equal(original ? 35 : 45, player["Tom"].Skills.CloseCombat.Current);
        }
    }

    [GameDataFact]
    public void TeacherOfMagicTest()
    {
        var player = new ServicePlayer("Drirr");
        player.SetGold(("Tom", 1000), ("Drirr", 0));
        Assert.False(player.Visit("LearnSpells 255 255 255 0 110 0"));
        Assert.Equal(["Shop_NoOneInYourPartyCanLearnMyKindOfMagic"], player.Messages);

        player.Game.Do("add_party_member PartyMember.Sira"); // Level 4
        player.SetGold(("Tom", 1000), ("Sira", 0));

        // The second is Hurry (10), the 8th Blinding spark (3), the 7th Light healing, which she knows
        Assert.True(player.Visit("LearnSpells 255 255 255 0 110 0", 2, 7, 8, Yes));
        Assert.Equal(18, player.List.Count);
        Assert.DoesNotContain(player.List, x => string.Concat(x.Text.GetBlocks().Select(y => y.Text)).Contains("DELETED", StringComparison.Ordinal));
        Assert.Equal(
            [player.Text(Base.SystemText.InvMsg_ThisSpellsLevelIsTooHigh), player.Text(Base.SystemText.InvMsg_ThisSpellIsAlreadyKnown)],
            player.Hints);
        Assert.Contains("33.0", Assert.Single(player.Questions));
        Assert.Equal(["InvMsg_XLearnedTheSpell"], player.Messages);
        Assert.Contains((SpellId)Base.Spell.BlindingSpark, player["Sira"].Magic.KnownSpells);
        Assert.Equal(4 * 85, player["Sira"].Magic.SpellStrengths[Base.Spell.BlindingSpark]);
        Assert.Equal(670, player.Gold("Tom") + player.Gold("Drirr") + player.Gold("Sira"));

        player.SetLife("Sira", 0); // She can't listen
        Assert.False(player.Visit("LearnSpells 255 255 255 0 110 0"));
        Assert.Equal(["Shop_NoOneInYourPartyCanLearnMyKindOfMagic"], player.Messages);
    }

    [GameDataFact]
    public void ScrollsTeachSpellsTest()
    {
        var scroll = (ItemId)Base.Item.BlindingSpark;
        var player = new ServicePlayer("Drirr");
        void Read(string name) => player.Play(new ReadSpellScrollEvent(player.Slot(name, scroll).Id));
        player.Give("Tom", scroll, 2);
        Read("Tom");
        Assert.Equal(["InvMsg_NoOneKnowsThisSpellClass"], player.Messages);

        player.Game.Do("add_party_member PartyMember.Sira");
        player.Clear();
        Read("Tom");
        Assert.Equal(["InvMsg_XLearnedTheSpell"], player.Messages);
        Assert.Contains((SpellId)Base.Spell.BlindingSpark, player["Sira"].Magic.KnownSpells);
        Assert.Equal(1, player.Slot("Tom", scroll).Amount);

        player.Clear();
        Read("Tom");
        Assert.Equal(["InvMsg_ThisSpellIsAlreadyKnown"], player.Messages);
        Assert.Equal(1, player.Slot("Tom", scroll).Amount);
    }

    [GameDataFact]
    public void OnlyOnePersonKnowsEachSchoolTest()
    {
        // Therefore the teachers needn't ask who wants to learn
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var schools = AssetMapping.Global.EnumerateAssetsOfType(AssetType.PartySheet)
            .Select(x => assets.LoadSheet(x))
            .Where(x => x?.Magic != null && x.Magic.SpellClasses != 0)
            .Select(x => x.Magic.SpellClasses)
            .ToArray();
        Assert.Equal([SpellClasses.DjiKas, SpellClasses.DjiKantos, SpellClasses.Druid, SpellClasses.OquloKamulos], schools.Order());
    }

    // ------------------------------------------------------------------ things

    [GameDataFact]
    public void RepairCostsPartOfTheValueTest()
    {
        var player = new ServicePlayer();
        player.SetGold(("Tom", 5000));
        var lance = player.Give("Tom", Base.Item.IskaiLance); // Worth 750.0
        lance.Flags = ItemSlotFlags.Broken;
        int last = player["Tom"].Inventory.EnumerateAll().Count(x => x.Item.Type == AssetType.Item); // What he wears comes first

        Assert.True(player.Visit("RepairItem 255 255 255 0 25 1", 1, last, Yes));
        Assert.Equal([player.Text(Base.SystemText.Shop_ThisItemIsNotBroken)], player.Hints);
        Assert.Contains("187.5", Assert.Single(player.Questions));
        Assert.Equal(["Shop_TheItemHasBeenRepaired"], player.Messages);
        Assert.Equal((ItemSlotFlags)0, lance.Flags);
        Assert.Equal(5000 - 1875, player.Gold("Tom"));

        Assert.True(player.Visit("AskOpinion 255 255 255 0 5 1", last, Yes));
        Assert.Equal(["Shop_TheItemHasBeenExaminedInformationIsNowAvailable"], player.Messages);
        Assert.Equal(ItemSlotFlags.ExtraInfo, lance.Flags);
        Assert.Equal(5000 - 1875 - 375, player.Gold("Tom"));

        Assert.False(player.Visit("AskOpinion 255 255 255 0 5 1", last, Cancel));
        Assert.Equal([player.Text(Base.SystemText.Shop_ThisItemHasAlreadyBeenExamined)], player.Hints);

        player.SetGold(("Tom", 10));
        lance.Flags = ItemSlotFlags.Broken;
        Assert.False(player.Visit("RepairItem 255 255 255 0 25 1", last));
        Assert.Equal(["Shop_ThePartyDoesNotHaveEnoughGold"], player.Messages);
    }

    [GameDataFact]
    public void OnlyTheThingsOfTheLeaderAreOfferedTest()
    {
        var player = new ServicePlayer("Drirr");
        player.Give("Drirr", Base.Item.IskaiLance);
        player.Visit("AskOpinion 255 255 255 0 5 1", Cancel);
        Assert.Equal(["Item.Overall", "Item.Shoes"], player.Items.Select(x => x.Slot.Item.ToString()));

        player.Game.Do("set_party_leader PartyMember.Drirr 0 0");
        player.Visit("AskOpinion 255 255 255 0 5 1", Cancel);
        Assert.Contains("Item.IskaiLance", player.Items.Select(x => x.Slot.Item.ToString()));
    }

    [GameDataFact]
    public void RechargingTest()
    {
        var player = new ServicePlayer();
        player.SetGold(("Tom", 1000));
        var blade = player.Give("Tom", Base.Item.Fireblade); // At most 15 charges, 10 enchantments
        blade.Charges = 13;
        blade.Enchantment = 8;

        // Overall, shoes, blade
        Assert.True(player.Visit("RestoreItemEnergy 255 255 255 0 50 0", 1, 3, 1, Yes));
        Assert.Equal([player.Text(Base.SystemText.Magic_ThisIsNotAMagicalItem)], player.Hints);
        Assert.Equal([2], player.Offers);
        Assert.Equal(["Shop_ThisItemHasBeenChargedWithMagicalEnergy"], player.Messages);
        Assert.Equal((14, 9), (blade.Charges, blade.Enchantment));
        Assert.Equal(950, player.Gold("Tom"));

        player.Visit("RestoreItemEnergy 255 255 255 0 50 0", 3, 1, Yes);
        player.Visit("RestoreItemEnergy 255 255 255 0 50 0", 3, Cancel);
        Assert.Equal([player.Text(Base.SystemText.Shop_ThisItemIsAlreadyFullyCharged)], player.Hints);

        blade.Charges = 1;
        player.Visit("RestoreItemEnergy 255 255 255 0 50 0", 3, Cancel);
        Assert.Equal([player.Text(Base.SystemText.Shop_ThisItemCannotBeRechargedAnymore)], player.Hints);

        blade.Enchantment = 1;
        player.SetGold(("Tom", 49));
        Assert.False(player.Visit("RestoreItemEnergy 255 255 255 0 50 0", 3));
        Assert.Equal(["Shop_ThePartyDoesNotHaveEnoughGold"], player.Messages);
    }

    // ------------------------------------------------------------------ food

    [GameDataFact]
    public void FoodIsSharedTest()
    {
        var player = new ServicePlayer("Drirr", "Sira");
        player.SetGold(("Tom", 104), ("Drirr", 0), ("Sira", 0));
        int[] before = [player.Food("Tom"), player.Food("Drirr"), player.Food("Sira")];
        Assert.True(player.Visit("OrderFood 255 255 255 0 5 1", 12, Yes));
        Assert.Equal([20], player.Offers);
        Assert.Equal(["Shop_TheRationsHaveBeenBought"], player.Messages);
        Assert.Equal(before.Select(x => x + 4), new[] { "Tom", "Drirr", "Sira" }.Select(player.Food));

        player.SetGold(("Tom", 4), ("Drirr", 0), ("Sira", 0));
        Assert.False(player.Visit("OrderFood 255 255 255 0 5 1"));
        Assert.Equal(["Shop_ThePartyDoesNotHaveEnoughGold"], player.Messages);
    }

    // ------------------------------------------------------------------ the original data

    /// <summary>Everyone who offers something, with a party that could use it. Nobody may fail or stay silent.</summary>
    [GameDataFact]
    public void EveryServiceOfTheGameWorksTest()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var all = EventCoverageTests.EnumerateEvents(assets).Where(x => x.Event is PlaceActionEvent).ToList();
        Assert.Equal(83, all.Count);

        foreach (var (source, e) in all.DistinctBy(x => (x.Source, x.Event.ToString())))
        {
            var place = (PlaceActionEvent)e;
            var player = new ServicePlayer("Drirr", "Sira", "Mellthas", "Khunag", "Harriet");
            player.SetGold(("Tom", 30000));
            player.Sheet("Tom").Combat.LifePoints.Max = 100; // Or the curse and the poison kill him in the first night
            foreach (var name in player.Game.Members.ToArray())
            {
                player.SetLife(name, 1);
                player.Sheet(name).Level = 30; // Good enough for all spells
            }

            player.Game.Do("change PartyMember.Tom TrainingPoints SetAmount 99");
            player.Afflict("Tom", PlayerCondition.Poisoned);
            player.Wear("Tom", ItemSlotId.Neck, Base.Item.PowerAmulet, ItemSlotFlags.Cursed | ItemSlotFlags.Broken);
            player.Wear("Tom", ItemSlotId.RightHand, Base.Item.Fireblade); // Without charges

            bool isFree = place.Price == 0;
            int[] consent = isFree ? [] : [Yes];
            int[] answers = place.Type switch
            {
                PlaceActionType.LearnCloseCombat or PlaceActionType.OrderFood => [1, .. consent],
                PlaceActionType.Heal => [1, 1, .. consent],
                PlaceActionType.Cure => [1, 1, .. consent],
                PlaceActionType.RemoveCurse => [1, .. consent],
                PlaceActionType.AskOpinion or PlaceActionType.RepairItem => [1, .. consent], // The amulet comes first
                PlaceActionType.RestoreItemEnergy => [2, 1, .. consent],
                PlaceActionType.SleepInRoom => consent,
                PlaceActionType.LearnSpells => null,
                _ => []
            };

            var texts = source.Type == AssetType.EventSet ? ((EventSetId)source).ToEventText() : ((MapId)source).ToMapText();
            if (place.Type == PlaceActionType.LearnSpells)
            {
                player.Visit(e.ToString()!["place_action ".Length..], texts, Cancel);
                int first = Enumerable.Range(0, player.List.Count).FirstOrDefault(x => player.List[x].Refusal.IsNone, -1);
                Assert.True(first >= 0, $"{e} in {source}");
                answers = [first + 1, .. consent];
            }

            bool success = player.Visit(e.ToString()!["place_action ".Length..], texts, answers);
            if (place.Type is PlaceActionType.Merchant or PlaceActionType.ScrollMerchant)
            {
                Assert.True(player.IsScreenOpen, $"{e} in {source}");
                var merchant = new MerchantId(AssetType.Merchant, place.MerchantNumber);
                Assert.False(player.Stock(merchant).IsEmpty, $"{e} in {source}");
                player.Close();
                Assert.False(player.IsScreenOpen);
            }
            else
            {
                Assert.True(success, $"{e} in {source}: {player}");
                Assert.NotEmpty(player.Messages);
                Assert.Equal(isFree, player.Gold("Tom") == 30000);
                Assert.Equal(isFree, player.Questions.Count == 0);
            }
        }
    }
}
