using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Combat;
using UAlbion.Game.Scenes;
using UAlbion.Game.Tests;
using Xunit;
using static UAlbion.Base.MonsterSheet;

namespace UAlbion.Tests;

// The round, the orders of the player and the end of a fight. Short names like A1 beside the tests number the rules
// of the original.
[Collection(GameDataCollection.Name)]
public class CombatRoundTests
{
    [GameDataFact] // R2
    public void WhoeverFallsLeavesHisSquareTest()
    {
        var fight = new TestFight("Drirr", "Sira");
        fight.Set(PlayerCondition.Unconscious, "Sira");
        fight.Change("Drirr", x => x.Combat.LifePoints.Current = 5);
        fight.Start((Skrinn1, 13)); // Right in front of Drirr
        Assert.Equal(-1, fight.TileOf("Sira"));
        Assert.Equal(19, fight.TileOf("Drirr"));

        fight.Change(13, x => x.Skills.CloseCombat.Current = 100);
        fight.Dice.Other = 1; // Drirr instead of Tom
        fight.Round();
        Assert.Equal(0, fight.LifePoints("Drirr"));
        Assert.Equal(-1, fight.TileOf("Drirr"));
        Assert.Null(fight.Battle.GetTile(19));
        Assert.False(fight.IsOver);
    }

    [GameDataFact] // R3
    public void MonstersDecideAtTheStartOfTheRoundTest()
    {
        // The monster aims at Tom's square, but Tom is faster and goes away
        var fight = new TestFight();
        fight.Change("Tom", x => x.Attributes.Speed.Current = 50);
        fight.Start((Skrinn1, 12));
        fight.Change(12, x => x.Skills.CloseCombat.Current = 100);
        fight.Give("Tom", CombatAction.Move, 19);
        fight.Round();
        Assert.Equal(19, fight.TileOf("Tom"));
        Assert.Equal(100, fight.LifePoints("Tom")); // Though he is still beside him

        fight.Round(); // Now he is hit
        Assert.Equal(90, fight.LifePoints("Tom"));
    }

    [GameDataFact] // R4
    public void TheFasterOneIsFirstTest()
    {
        foreach (bool tomIsFaster in new[] { true, false })
        {
            var fight = new TestFight();
            fight.Change("Tom", x =>
            {
                x.Attributes.Speed.Current = (ushort)(tomIsFaster ? 31 : 29);
                x.Skills.CloseCombat.Current = 100;
            });
            fight.Start((Skrinn1, 12));
            fight.Change(12, x =>
            {
                x.Attributes.Speed.Current = 30;
                x.Skills.CloseCombat.Current = 100;
            });

            fight.Give("Tom", CombatAction.Melee, 12);
            fight.Round();
            Assert.Equal(tomIsFaster ? [12, 18] : [18, 12], fight.Shown.OfType<CombatHitEvent>().Select(x => x.TileIndex));
        }
    }

    [GameDataFact] // R5
    public void WithoutAnOrderNothingHappensTest()
    {
        var fight = new TestFight();
        fight.Change("Tom", x => x.Skills.CloseCombat.Current = 100);
        fight.Start((Skrinn1, 12));
        fight.Change(12, x => x.Combat.BaseAttack = 0);
        Assert.Empty(fight.Round());
        Assert.Empty(fight.Shown);
        Assert.Equal(100, fight.LifePoints(12));
        Assert.Equal(18, fight.TileOf("Tom"));
    }

    [GameDataFact] // R5
    public void WhoeverCantDoItAnyMoreForgetsHisOrderTest()
    {
        var fight = new TestFight();
        fight.Change("Tom", x => x.Skills.CloseCombat.Current = 100);
        fight.Start((Skrinn1, 12));
        fight.Change(12, x => x.Combat.BaseAttack = 0);
        fight.Give("Tom", CombatAction.Melee, 12);
        fight.Set(PlayerCondition.Asleep, "Tom");
        Assert.Empty(fight.Round());
        Assert.Empty(fight.Shown);
        Assert.Equal(100, fight.LifePoints(12));
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);
    }

    [Theory] // R6
    [InlineData(PlayerCondition.Poisoned, true, true, true, true)]
    [InlineData(PlayerCondition.Blind, true, true, true, true)]
    [InlineData(PlayerCondition.Irritated, true, true, true, false)]
    [InlineData(PlayerCondition.Insane, true, true, true, false)]
    [InlineData(PlayerCondition.Panicking, false, true, true, false)]
    [InlineData(PlayerCondition.Fleeing, false, false, true, false)]
    [InlineData(PlayerCondition.Asleep, false, false, false, false)]
    [InlineData(PlayerCondition.Paralysed, false, false, false, false)]
    [InlineData(PlayerCondition.Unconscious, false, false, false, false)]
    public void EveryActionHasItsOwnConditionsTest(PlayerCondition condition, bool attack, bool move, bool flee, bool magic)
    {
        void Check(bool expected, CombatAction action) => Assert.Equal(expected, (CombatConditions.Forbidding(action) & condition.ToFlag()) == 0);
        Check(attack, CombatAction.Melee);
        Check(attack, CombatAction.Ranged);
        Check(move, CombatAction.Move);
        Check(flee, CombatAction.Retreat);
        Check(magic, CombatAction.CastSpell);
        Check(condition is not (PlayerCondition.Panicking or PlayerCondition.Insane), CombatAction.UseItem);
    }

    [GameDataFact] // R8
    public void WonLostAndFledTest()
    {
        var won = new TestFight();
        won.Change("Tom", x => (x.Skills.CloseCombat.Current, x.Combat.BaseAttack) = (100, 200));
        won.Start((Skrinn1, 12));
        won.Give("Tom", CombatAction.Melee, 12);
        won.Round();
        Assert.Equal(CombatResult.Victory, won.Result);

        var lost = new TestFight("Drirr");
        lost.Place("Drirr", 29);
        lost.Change("Tom", x => x.Combat.LifePoints.Current = 1);
        lost.Set(PlayerCondition.Insane, "Drirr"); // Doesn't count
        lost.Start((Skrinn1, 12));
        lost.Change(12, x => (x.Skills.CloseCombat.Current, x.Attributes.Speed.Current) = (100, 99));
        lost.Round();
        Assert.Equal(CombatResult.PartyKilled, lost.Result);

        var fled = new TestFight("Drirr");
        fled.Place("Drirr", 29);
        fled.Change("Tom", x => x.Combat.LifePoints.Current = 1);
        fled.Start((Skrinn1, 12));
        fled.Change(12, x => x.Skills.CloseCombat.Current = 100);
        fled.Give("Drirr", CombatAction.Retreat);
        fled.Round();
        Assert.Equal(CombatResult.Retreat, fled.Result); // Drirr got away
        Assert.False(fled.Game.Observer.IsGameOver);
    }

    [GameDataFact] // O1, O3
    public void AnOrderToAttackStaysUntilTheTargetIsGoneTest()
    {
        var fight = new TestFight();
        fight.Change("Tom", x => (x.Skills.CloseCombat.Current, x.Combat.BaseAttack) = (100, 40));
        fight.Start((Skrinn1, 12), (Skrinn1, 0));
        fight.Change(12, x => x.Combat.BaseAttack = 0);
        fight.Change(0, x => x.Combat.BaseAttack = 0);
        fight.Give("Tom", CombatAction.Melee, 12);

        fight.Round();
        Assert.Equal(60, fight.LifePoints(12));
        Assert.Equal(40, fight.Battle.GetLastDamage(fight.Monster(12))); // For the tactical map
        fight.Give("Tom", CombatAction.Melee, 12);
        Assert.Equal(0, fight.Battle.GetLastDamage(fight.Monster(12)));
        Assert.Equal((CombatAction.Melee, 12), (fight.Order("Tom").Action, fight.Order("Tom").Target));
        fight.Round();
        Assert.Equal(20, fight.LifePoints(12));
        fight.Round();
        Assert.Null(fight.Monster(12));
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);
        Assert.Empty(fight.Round());
    }

    [GameDataFact] // O2, O6
    public void WalkingTest()
    {
        var fight = new TestFight("Drirr");
        fight.Place("Tom", 18);
        fight.Place("Drirr", 24);
        fight.Change("Tom", x => x.Attributes.Speed.Current = 60);
        fight.Start((Skrinn1, 0));
        fight.Change(0, x => x.Combat.BaseAttack = 0);

        // Two steps for Tom, one for Drirr. Only in the last two rows, and not where the other one wants to go
        fight.Do(new BeginCombatTargetPickEvent(Base.PartySheet.Tom, CombatAction.Move));
        Assert.Equal(new CombatSquaresEvent(Bits(19, 20, 25, 26), 0), fight.Shown.Last());
        fight.Do(new CombatTilePickedEvent(21)); // Too far
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);
        fight.Do(new CombatTilePickedEvent(25));
        Assert.Equal((CombatAction.Move, 25), (fight.Order("Tom").Action, fight.Order("Tom").Target));

        fight.Do(new BeginCombatTargetPickEvent(Base.PartySheet.Drirr, CombatAction.Move));
        Assert.Equal(new CombatSquaresEvent(Bits(19), Bits(25)), fight.Shown.Last());
        fight.Do(new CombatTilePickedEvent(25));
        Assert.Equal(CombatAction.None, fight.Order("Drirr").Action);
        fight.Do(new CancelCombatPickEvent());
        fight.Do(new CombatTilePickedEvent(19));
        Assert.Equal(CombatAction.None, fight.Order("Drirr").Action);

        fight.Round();
        Assert.Equal((25, 24), (fight.TileOf("Tom"), fight.TileOf("Drirr")));
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action); // Carried out
    }

    static uint Bits(params int[] tiles) => tiles.Aggregate(0u, (bits, x) => bits | CombatGrid.Bit(x));

    [GameDataFact] // O4, O5
    public void ChoosingATargetTest()
    {
        var fight = new TestFight();
        fight.Place("Tom", 19);
        fight.Start((Skrinn1, 0), (Skrinn1, 14), (Skrinn1, 12));

        fight.Do(new BeginCombatTargetPickEvent(Base.PartySheet.Tom, CombatAction.Melee));
        Assert.Equal(new CombatSquaresEvent(Bits(14, 12), 0), fight.Shown.Last());
        fight.Do(new CombatTilePickedEvent(0));
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);
        fight.Do(new CombatTilePickedEvent(14));
        Assert.Equal(14, fight.Order("Tom").Target);

        // A long-range weapon reaches everybody, but not without ammunition: also not with his fists
        fight.Change("Tom", x => x.Inventory.RightHand.Set(Base.Item.Bow, 1));
        fight.Shown.Clear();
        fight.Do(new BeginCombatTargetPickEvent(Base.PartySheet.Tom, CombatAction.Melee));
        Assert.Empty(fight.Shown);

        fight.Change("Tom", x => x.Inventory.LeftHand.Set(Base.Item.Arrow, 1));
        fight.Do(new BeginCombatTargetPickEvent(Base.PartySheet.Tom, CombatAction.Melee));
        Assert.Equal(new CombatSquaresEvent(Bits(0, 14, 12), 0), fight.Shown.Last());
        fight.Do(new CombatTilePickedEvent(0));
        Assert.Equal((CombatAction.Ranged, 0), (fight.Order("Tom").Action, fight.Order("Tom").Target));
    }

    [GameDataFact] // O3
    public void AnotherWeaponEndsTheOrderTest()
    {
        var fight = new TestFight();
        fight.Start((Skrinn1, 12));
        fight.Change(12, x => x.Combat.BaseAttack = 0);
        fight.Give("Tom", CombatAction.Melee, 12);
        fight.Round();
        Assert.Equal(CombatAction.Melee, fight.Order("Tom").Action);

        fight.Change("Tom", x =>
        {
            x.Inventory.RightHand.Set(Base.Item.Bow, 1);
            x.Inventory.LeftHand.Set(Base.Item.Arrow, 1);
        });
        fight.Round();
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);
    }

    [GameDataFact] // O7
    public void OnlyFromTheLastRowTest()
    {
        var fight = new TestFight();
        fight.Place("Tom", 18);
        fight.Start((Skrinn1, 0));
        fight.Change(0, x => x.Combat.BaseAttack = 0);
        Assert.Equal(Base.SystemText.Combat_CannotGetAway, fight.Battle.GetObstacle(fight.Member("Tom"), CombatAction.Retreat));
        fight.Give("Tom", CombatAction.Retreat);
        Assert.Equal(CombatAction.None, fight.Order("Tom").Action);

        fight.Give("Tom", CombatAction.Move, 24);
        fight.Round();
        Assert.Null(fight.Battle.GetObstacle(fight.Member("Tom"), CombatAction.Retreat));
        fight.Give("Tom", CombatAction.Retreat);
        fight.Round();
        Assert.Equal(CombatResult.Retreat, fight.Result);
        Assert.Equal(PlayerConditions.None, fight.Conditions("Tom")); // C5
    }

    [GameDataFact] // O8
    public void ASpellIsCastUntilThePointsAreGoneTest()
    {
        var fight = new TestFight("Sira");
        fight.Place("Sira", 24);
        fight.Change("Sira", x =>
        {
            (x.Magic.SpellPoints.Current, x.Magic.SpellPoints.Max) = (20, 100);
            x.Inventory.Slots[0].Set(Base.Item.TriifalaiSeed, 1); // Otherwise she refuses
        });
        fight.Start((Skrinn1, 0));
        fight.Change(0, x => (x.Combat.BaseAttack, x.Combat.LifePoints.Current, x.Combat.LifePoints.Max) = (0, 900, 900));
        int cost = fight.Game.Assets.LoadSpell(Base.Spell.FrostSplinter).Cost;
        fight.Give("Sira", CombatAction.CastSpell, 0, Base.Spell.FrostSplinter);

        for (int points = 20 - cost; points >= cost; points -= cost)
        {
            fight.Round();
            Assert.Equal(points, fight.Sheet("Sira").Magic.SpellPoints.Current);
            Assert.Equal((CombatAction.CastSpell, 0), (fight.Order("Sira").Action, fight.Order("Sira").Target));
        }

        fight.Round();
        Assert.Equal(CombatAction.None, fight.Order("Sira").Action);
        Assert.InRange(fight.LifePoints(0), 1, 899);
    }

    [GameDataFact] // O8, F5
    public void AMagicItemIsUsedUntilItIsEmptyTest()
    {
        foreach (bool original in new[] { false, true })
        {
            var fight = new TestFight("Drirr");
            fight.Place("Drirr", 24);
            if (original)
                fight.UseOriginalFaults();
            fight.Item(Base.Item.Dagger, x => x.Spell = Base.Spell.LightningStrike);
            fight.Item(Base.Item.Sword, x => x.Spell = Base.Spell.FrostSplinter);
            fight.Change("Tom", x =>
            {
                x.Attributes.Speed.Current = 20;
                x.Inventory.Slots[0].Set(Base.Item.Dagger, 1, 0, 2);
            });
            fight.Change("Drirr", x => x.Inventory.Slots[0].Set(Base.Item.Sword, 1, 0, 9));
            fight.Start((Skrinn1, 0));
            fight.Change(0, x => (x.Combat.BaseAttack, x.Combat.LifePoints.Current, x.Combat.LifePoints.Max) = (0, 9000, 9000));
            fight.Give("Tom", CombatAction.UseItem, 0, default, Base.Item.Dagger);
            fight.Give("Drirr", CombatAction.UseItem, 0, default, Base.Item.Sword);

            fight.Round();
            Assert.Equal((1, 8), (fight.Sheet("Tom").Inventory.Slots[0].Charges, fight.Sheet("Drirr").Inventory.Slots[0].Charges));
            Assert.InRange(fight.LifePoints(0), 1, 8999);
            Assert.Equal(CombatAction.UseItem, fight.Order("Drirr").Action);
            Assert.Equal(original ? CombatAction.None : CombatAction.UseItem, fight.Order("Tom").Action); // His wasn't the last spell

            fight.Round();
            Assert.Equal(CombatAction.None, fight.Order("Tom").Action); // Empty now
        }
    }

    [GameDataFact] // M11, E5
    public void WhoeverFleesTakesHisThingsAlongTest()
    {
        var fight = new TestFight();
        fight.Start((Skrinn1, 0));
        fight.Change(0, x =>
        {
            (x.Morale, x.ExperienceReward) = (0, 100);
            x.Inventory.Slots[3].Set(Base.Item.Torch, 2);
        });
        int before = fight.Sheet("Tom").Combat.ExperiencePoints;
        fight.Round();
        Assert.Equal(CombatResult.Victory, fight.Result);
        Assert.Equal(["TextDialog"], fight.Game.Windows.Where(x => x is not CombatDialog).Select(x => x.GetType().Name));
        fight.CloseTexts();
        Assert.Equal(before + 100, fight.Sheet("Tom").Combat.ExperiencePoints);
    }

    [GameDataFact] // O9
    public void TheEnemiesComeCloserAtOnceTest()
    {
        var fight = new TestFight();
        fight.Start((Skrinn1, 0), (Skrinn1, 8));
        Assert.True(fight.Battle.CanAdvance);
        fight.Game.Exchange.RaiseA(new CombatAdvancePartyEvent(), null);
        fight.Wait(200);
        Assert.NotNull(fight.Monster(6));
        Assert.NotNull(fight.Monster(14));
        Assert.Equal(18, fight.TileOf("Tom"));
        Assert.False(fight.Battle.CanAdvance);
    }

    [GameDataFact] // E1, E2, E3
    public void TheSpoilsTest()
    {
        var fight = new TestFight("Drirr", "Sira");
        fight.Place("Sira", 29);
        fight.Change("Sira", x => x.Attributes.Speed.Current = 50); // She is away before Tom strikes
        fight.Change("Tom", x => (x.Skills.CloseCombat.Current, x.Combat.BaseAttack) = (100, 200));
        fight.Start((Skrinn1, 12));
        fight.Change(12, x =>
        {
            x.ExperienceReward = 100;
            x.Combat.BaseAttack = 0;
            x.Inventory.RightHand.Set(Base.Item.Sword, 1);
            x.Inventory.Slots[3].Set(Base.Item.Torch, 2, 0, 3);
            x.Inventory.Gold.Set(AssetId.Gold, 50);
        });
        var before = fight.Game.Members.ToDictionary(x => x, x => fight.Sheet(x).Combat.ExperiencePoints);
        fight.Give("Tom", CombatAction.Melee, 12);
        fight.Give("Sira", CombatAction.Retreat);
        fight.Round();

        // Sira fled and still gets her part
        Assert.Equal(-1, fight.TileOf("Sira"));
        Assert.Single(fight.Shown.OfType<CombatFleeEvent>());
        Assert.Equal(CombatResult.Victory, fight.Result);
        // The box with the experience is on top of the loot
        Assert.False(fight.IsOver);
        var windows = fight.Game.Windows.Cast<UAlbion.Game.Gui.Controls.Dialog>().Where(x => x is not CombatDialog).OrderBy(x => x.Depth).Select(x => x.GetType().Name);
        Assert.Equal(["BattleLootDialog", "TextDialog"], windows);
        fight.CloseTexts();
        Assert.Equal(["BattleLootDialog"], windows);
        Assert.False(fight.IsOver);
        foreach (var (name, experience) in before)
            Assert.Equal(experience + 33, fight.Sheet(name).Combat.ExperiencePoints);
    }

    [GameDataFact] // E4
    public void LeavingThingsBehindTest()
    {
        var fight = new TestFight();
        fight.Change("Tom", x => (x.Skills.CloseCombat.Current, x.Combat.BaseAttack) = (100, 200));
        fight.Change("Tom", x => x.Attributes.Strength.Current = 50);
        fight.Start((Skrinn1, 12));
        fight.Change(12, x =>
        {
            x.ExperienceReward = 0;
            x.Inventory.Slots[3].Set(Base.Item.Torch, 2, 0, 3);
        });
        fight.Give("Tom", CombatAction.Melee, 12);
        fight.Round();
        fight.Do(new DismissMessageEvent()); // The experience

        fight.Do(new UiRightClickEvent());
        Assert.False(fight.IsOver); // Really?
        Assert.Contains(fight.Game.Windows, x => x.GetType().Name == "YesNoMessageBox");
        fight.Do(new RespondEvent(1));
        Assert.True(fight.IsOver);
        Assert.Equal(0, fight.Sheet("Tom").Inventory.EnumerateAll().Count(x => !x.Item.IsNone));
    }

    [GameDataFact] // E4
    public void AVitalThingAndNoRoomForItTest()
    {
        var fight = new TestFight();
        fight.Game.Exchange.Attach(new UAlbion.Game.Gui.Inventory.InventoryScreenManager());
        fight.Change("Tom", x =>
        {
            for (int i = 0; i < 24; i++)
                x.Inventory.Slots[i].Set(Base.Item.Sword, 1);
        });
        fight.Start((Skrinn1, 12));
        fight.Change(12, x =>
        {
            x.Inventory.Slots[3].Set(Base.Item.BeastmastersKey, 1);
            x.Inventory.Slots[4].Set(Base.Item.Dagger, 1);
        });
        fight.Do(new CombatDamageEvent(12, 1000));
        fight.Do(new DismissMessageEvent());

        // It can be neither taken nor left
        var key = fight.Game.Assets.LoadStringSafe(fight.Item(Base.Item.BeastmastersKey).Name);
        fight.Press(key);
        fight.Do(new UiRightClickEvent());
        fight.Do(new DismissMessageEvent()); // It is vital
        Assert.False(fight.IsOver);
        Assert.Single(fight.Buttons()[TestFight.Compress(key)]);

        // But the party can throw away something else, and then the fight can be left with the key
        fight.Press("Character screen");
        Assert.Equal(SceneId.Inventory, fight.Game.Scene);
        fight.Do(new UAlbion.Game.Events.Inventory.InventoryPickupEvent(1, new InventoryId((UAlbion.Formats.Ids.SheetId)Base.PartySheet.Tom), ItemSlotId.Slot0));
        fight.Do(new UAlbion.Game.Events.Inventory.InventoryDestroyItemInHandEvent());
        fight.Do(new UAlbion.Game.Events.Inventory.InventoryCloseEvent());
        Assert.Equal(SceneId.Combat, fight.Game.Scene);
        fight.Press(key);
        fight.Do(new UiRightClickEvent());
        fight.Do(new RespondEvent(1)); // The dagger can stay
        Assert.True(fight.IsOver);
        Assert.Contains(fight.Sheet("Tom").Inventory.EnumerateAll(), x => x.Item == Base.Item.BeastmastersKey);
    }

    [GameDataFact] // E4, together with the hand of the inventory
    public void NothingStaysInTheHandBehindTheLootTest()
    {
        var fight = new TestFight();
        fight.Game.Exchange.Attach(new UAlbion.Game.Gui.Inventory.InventoryScreenManager());
        fight.Start((Skrinn1, 12));
        fight.Change(12, x => x.Inventory.Slots[3].Set(Base.Item.BeastmastersKey, 1));
        fight.Change("Tom", x => x.Inventory.Slots[0].Set(Base.Item.Sword, 1));
        fight.Do(new CombatDamageEvent(12, 1000));
        fight.Do(new DismissMessageEvent());
        var trade = fight.Game.Exchange.Resolve<UAlbion.Game.State.Player.IInventoryManager>();
        var tom = new InventoryId((UAlbion.Formats.Ids.SheetId)Base.PartySheet.Tom);

        // Closed with the sword in the hand: it goes back, and the loot is still there
        fight.Press("Character screen");
        fight.Do(new UAlbion.Game.Events.Inventory.InventoryPickupEvent(1, tom, ItemSlotId.Slot0));
        Assert.Equal(Base.Item.Sword, trade.ItemInHand.Item);
        fight.Do(new UAlbion.Game.Events.Inventory.InventoryCloseEvent());
        Assert.True(trade.ItemInHand.Item.IsNone);
        Assert.Equal(Base.Item.Sword, fight.Sheet("Tom").Inventory.Slots[0].Item);
        Assert.Equal(SceneId.Combat, fight.Game.Scene);
        Assert.Equal(Base.Item.BeastmastersKey, Assert.Single(fight.Game.Windows.OfType<UAlbion.Game.Gui.Dialogs.BattleLootDialog>()).Slots.Single().Item);

        // Another game begins meanwhile: neither the sword nor the loot come along
        fight.Press("Character screen");
        fight.Do(new UAlbion.Game.Events.Inventory.InventoryPickupEvent(1, tom, ItemSlotId.Slot0));
        fight.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
        Assert.True(trade.ItemInHand.Item.IsNone);
        Assert.Equal(SceneId.World2D, fight.Game.Scene);
        Assert.Empty(fight.Game.Windows);
        Assert.DoesNotContain(fight.Sheet("Tom").Inventory.EnumerateAll(), x => x.Item == Base.Item.Sword || x.Item == Base.Item.BeastmastersKey);
    }

    [GameDataFact] // E4
    public void ALotOfLootFitsOnTheScreenTest()
    {
        // The largest group of the game leaves 46 different piles
        var fight = new TestFight();
        fight.Start((Skrinn1, 12), (Skrinn1, 0));
        var things = Enum.GetValues<Base.Item>()
            .Select(x => fight.Game.Assets.LoadItem(x))
            .Where(x => x != null && fight.Game.Assets.LoadStringSafe(x.Name).Length > 3 && (x.Flags & ItemFlags.PlotItem) == 0)
            .DistinctBy(x => fight.Game.Assets.LoadStringSafe(x.Name))
            .Take(45)
            .Append(fight.Item(Base.Item.BeastmastersKey))
            .ToList();
        foreach (var (tile, first) in new[] { (0, 0), (12, 23) })
            fight.Change(tile, x =>
            {
                for (int i = 0; i < 23; i++)
                    x.Inventory.Slots[i].Set(things[first + i].Id, 1);
            });
        fight.Do(new CombatDamageEvent(-1, 1000));
        fight.Do(new DismissMessageEvent());

        var window = fight.Game.Windows.OfType<UAlbion.Game.Gui.Dialogs.BattleLootDialog>().Single();
        Assert.Equal(46, window.Slots.Count);
        Assert.Equal(Base.Item.BeastmastersKey, window.Slots[0].Item); // Vital things first
        var seen = new HashSet<string>();
        for (int page = 0; page < 7; page++)
        {
            Assert.InRange(window.GetSize().Y, 50, 192); // Above the status bar
            var buttons = fight.Buttons();
            foreach (var text in new[] { "Takeall", "Closewindow", "Characterscreen" })
                Assert.Single(buttons[text]);
            seen.UnionWith(things.Select(x => TestFight.Compress(fight.Game.Assets.LoadStringSafe(x.Name))).Where(buttons.Contains));
            fight.Press(">");
        }

        Assert.Equal(46, seen.Count);
    }

    [GameDataFact] // E2, P2
    public void WhoGetsHowMuchExperienceTest()
    {
        // The unconscious get nothing, everybody else at least one point
        foreach (ushort experience in new ushort[] { 0, 101 })
        {
            var fight = new TestFight("Drirr", "Sira");
            fight.Start((Skrinn1, 12));
            fight.Change(12, x => x.ExperienceReward = experience);
            fight.Set(PlayerCondition.Unconscious, "Drirr");
            var before = fight.Game.Members.ToDictionary(x => x, x => fight.Sheet(x).Combat.ExperiencePoints);
            fight.Do(new CombatDamageEvent(12, 1000));
            int share = experience == 0 ? 1 : 50;
            Assert.NotNull(fight.OpenText);
            fight.CloseTexts();
            Assert.Equal(
                [("Tom", share), ("Drirr", 0), ("Sira", share)],
                before.Select(x => (x.Key, fight.Sheet(x.Key).Combat.ExperiencePoints - x.Value)));
        }
    }

    [GameDataFact] // C5
    public void ConditionsOfTheFightEndWithItTest()
    {
        var fight = new TestFight("Drirr");
        fight.Start((Skrinn1, 12));
        fight.Set(PlayerCondition.Paralysed, "Drirr");
        fight.Set(PlayerCondition.Irritated, "Drirr");
        fight.Set(PlayerCondition.Poisoned, "Drirr");
        fight.Do(new CombatDamageEvent(12, 1000));
        Assert.Equal(PlayerConditions.Poisoned, fight.Conditions("Drirr"));
    }

    [GameDataFact] // R7, C5
    public void TheClockOfTheFightStandsStillInTheMenuTest()
    {
        var fight = new TestFight();
        fight.Change("Tom", x => (x.Skills.CloseCombat.Current, x.Attributes.Speed.Current) = (100, 40));
        fight.Start((Skrinn1, 12));
        fight.Change(12, x => x.Skills.CloseCombat.Current = 100);
        fight.Give("Tom", CombatAction.Melee, 12);
        var round = fight.Game.Exchange.RaiseA(new BeginCombatRoundEvent(), null);
        fight.Wait(3);

        fight.Do(new PushSceneEvent(SceneId.MainMenu));
        int texts = fight.Texts.Count;
        fight.Wait(500);
        Assert.False(round.IsCompleted);
        Assert.Equal(100, fight.LifePoints("Tom"));
        Assert.Equal(texts, fight.Texts.Count);

        fight.Do(new PopSceneEvent());
        fight.Wait(500, () => round.IsCompleted);
        Assert.True(round.IsCompleted);
        Assert.Equal((90, 90), (fight.LifePoints("Tom"), fight.LifePoints(12)));
    }
}
