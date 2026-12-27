using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Magic;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

// Short names like A1 beside the tests number the rules of the original.
[Collection(GameDataCollection.Name)]
public class FieldMagicTests
{
    static void MakeMagician(WildernessPlayer player, int points, params Base.Spell[] spells) => player.Change("Sira", x =>
    {
        x.Magic.KnownSpells.Clear();
        foreach (var spell in spells)
            x.Magic.KnownSpells.Add(spell);
        (x.Magic.SpellPoints.Current, x.Magic.SpellPoints.Max) = ((ushort)points, 100);
        x.Magic.SpellStrengths[Base.Spell.LightHealing] = 5000;
        (x.Combat.LifePoints.Current, x.Attributes.Stamina.Current, x.Attributes.MagicTalent.Current) = (30, 0, 25);
        x.Inventory.Slots[0].Set(Base.Item.TriifalaiSeed, 5);
    });

    [GameDataFact] // G5, G6
    public void ASpellIsPaidForInAnyCaseTest()
    {
        var player = new WildernessPlayer("Sira");
        MakeMagician(player, 7, Base.Spell.LightHealing);
        player.Change("Tom", x => x.Combat.LifePoints.Current = 100);
        var spell = new CastPartySpellEvent(Base.PartyMember.Sira, Base.Spell.LightHealing, Base.PartyMember.Tom);
        player.Game.Do(spell); // He doesn't need it
        Assert.Equal((2, 30), (player["Sira"].Magic.SpellPoints.Current, player.Life("Sira")));
        Assert.Equal([new LifePointsChangedEvent(Base.PartyMember.Tom, 12)], player.Numbers); // P1

        player.Game.Do(spell); // Three points are missing, each costs two life points
        Assert.Equal((0, 24), (player["Sira"].Magic.SpellPoints.Current, player.Life("Sira")));
        Assert.Equal(5000 + 2 * 100, player["Sira"].Magic.SpellStrengths[Base.Spell.LightHealing]);

        player.Change("Sira", x => x.Combat.LifePoints.Current = 9);
        player.Game.Do(spell); // She can't pay ten
        Assert.Equal((0, 9), (player["Sira"].Magic.SpellPoints.Current, player.Life("Sira")));
        player.Change("Sira", x => x.Combat.LifePoints.Current = 10);
        player.Change("Tom", x => x.Combat.LifePoints.Current = 1);
        player.Game.Do(spell); // Exactly enough: she falls, and it still helps him
        Assert.Equal((0, 14), (player.Life("Sira"), player.Life("Tom"))); // 13 % by now
        Assert.Equal(PlayerConditions.Unconscious, player.Conditions("Sira"));
    }

    [GameDataFact] // W1, W2
    public void ListOfSpellsTest()
    {
        var player = new WildernessPlayer("Sira");
        MakeMagician(player, 14, Base.Spell.Light, Base.Spell.FrostSplinter, Base.Spell.LightHealing, Base.Spell.HealBlindness, Base.Spell.FrostAvalanche);
        IEnumerable<(Base.Spell, SpellState, int?, int)> List(SpellEnvironments place) => SpellChoice
            .ListFor(player.Member("Sira").Effective, place, player.Game.Assets.LoadSpell)
            .Select(x => ((Base.Spell)x.Spell.Id.Id, x.State, x.Count, x.PriceInLife));

        Assert.Equal(
        [
            (Base.Spell.FrostSplinter, SpellState.WrongPlace, null, 0),
            (Base.Spell.FrostAvalanche, SpellState.WrongPlace, null, 0),
            (Base.Spell.LightHealing, SpellState.Possible, 2, 0),
            (Base.Spell.HealBlindness, SpellState.Possible, 2, 0),
            (Base.Spell.Light, SpellState.Possible, 3, 0)
        ], List(SpellEnvironments.City));
        Assert.Equal(
        [
            (Base.Spell.FrostSplinter, SpellState.Possible, 1, 0),
            (Base.Spell.FrostAvalanche, SpellState.TooExpensive, 0, 32), // She has only 30 life points
            (Base.Spell.LightHealing, SpellState.Possible, 2, 0),
            (Base.Spell.HealBlindness, SpellState.WrongPlace, null, 0),
            (Base.Spell.Light, SpellState.WrongPlace, null, 0)
        ], List(SpellEnvironments.Combat));

        player.Change("Sira", x => x.Combat.LifePoints.Current = 32);
        Assert.Contains((Base.Spell.FrostAvalanche, SpellState.CostsLife, 1, 32), List(SpellEnvironments.Combat));
    }

    [GameDataFact] // G7
    public void ThingsWithMagicTest()
    {
        var player = new WildernessPlayer("Sira");
        player.Change("Tom", x =>
        {
            x.Inventory.Slots[0].Set(Base.Item.SerpentStaff, 1, 0, 1); // Regeneration
            x.Inventory.Slots[1].Set(Base.Item.LightHealing, 1, 0, 1); // A scroll can be used up like that as well
            x.Inventory.Slots[2].Set(Base.Item.FireRing, 1, 0, 5);
            x.Inventory.Slots[3].Set(Base.Item.CrystalStaff, 1, ItemSlotFlags.Broken, 5);
        });
        InventorySlotId Slot(int i) => player["Tom"].Inventory.Slots[i].Id;
        var inventory = player.Game.Exchange.Resolve<Game.State.Player.IInventoryManager>();
        Assert.Equal(TextId.None, inventory.WhyNotActivate(Slot(0)));
        Assert.Equal(Base.SystemText.InvMsg_WrongSpellArea, inventory.WhyNotActivate(Slot(2)));
        Assert.Equal(Base.SystemText.InvMsg_ItemIsBroken, inventory.WhyNotActivate(Slot(3)));

        player.Answer(new CastPartyItemSpellEvent(Base.PartyMember.Tom, Slot(0)), 1);
        Assert.Equal(60, player.Life("Tom"));
        Assert.Equal(0, player["Tom"].Inventory.Slots[0].Charges);
        Assert.Equal(Base.Item.SerpentStaff, player["Tom"].Inventory.Slots[0].Item);
        Assert.Equal(Base.SystemText.InvMsg_HasNoChargesLeft, inventory.WhyNotActivate(Slot(0)));

        player.Answer(new CastPartyItemSpellEvent(Base.PartyMember.Tom, Slot(1)), 1);
        Assert.Equal(72, player.Life("Tom"));
        Assert.True(player["Tom"].Inventory.Slots[1].Item.IsNone);
    }

    [GameDataFact]
    public void SpellsWithConditionsOfTheirOwnTest()
    {
        var player = new WildernessPlayer("Sira");
        MakeMagician(player, 100, Base.Spell.Recuperation);
        player.Change("Sira", x => x.Magic.SpellClasses = SpellClasses.DjiKantos);
        player.Game.Do(new CastPartySpellEvent(Base.PartyMember.Sira, Base.Spell.Recuperation));
        Assert.Equal(1, player.CountMessages(Base.SystemText.Magic_NobodyIsTired));
        Assert.Equal((90, 10), (player["Sira"].Magic.SpellPoints.Current, player.Life("Tom"))); // Paid for nothing

        player.Game.Do(new CastPartySpellEvent(Base.PartyMember.Sira, Base.Spell.MapView)); // Not outside
        Assert.Equal(1, player.CountMessages(Base.SystemText.Magic_ThisSpellOnlyWorksIn3DMaps));

        player.Game.Do(new CastPartySpellEvent(Base.PartyMember.Sira, Base.Spell.Fireball, Base.PartyMember.Tom)); // Only in a fight
        Assert.Equal(82, player["Sira"].Magic.SpellPoints.Current);
    }
}
