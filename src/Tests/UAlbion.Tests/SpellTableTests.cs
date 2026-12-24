using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Magic;
using UAlbion.Game.State;
using Xunit;
using static UAlbion.Base.MonsterSheet;

namespace UAlbion.Tests;

/// <summary>
/// Every spell of the game cast once, and everything that has changed afterwards compared with the rules of the original.
/// With the environment variable ALBION_SPELL_TABLE the results are written to a file.
/// </summary>
[Collection(GameDataCollection.Name)]
public class SpellTableTests
{
    const int Strength = 50;
    const int Talent = 30;
    const int WeakTile = 0, ToughTile = 2, OtherRowTile = 7; // In front of Tom there is nobody

    // Life points always 200, spell points 100. "a" has no magic resistance, "b" 20, "c" none, and stands in another row.
    // Tom is the caster, he and Drirr have 40 of 200 life points
    static readonly Dictionary<Base.Spell, string> InAFight = new()
    {
        [Base.Spell.ThornSnare] = "a Paralysed",
        [Base.Spell.Hurry] = "Drirr Accelerated 6",
        [Base.Spell.ViewOfLife] = "life visible",
        [Base.Spell.FrostSplinter] = "a -13 Frozen 2",
        [Base.Spell.FrostCrystal] = "a -9 Frozen 2, b -5 Frozen 2",
        [Base.Spell.FrostAvalanche] = "a -13 Frozen 2, b -8 Frozen 2, c -13 Frozen 2",
        [Base.Spell.LightHealing] = "Drirr +25",
        [Base.Spell.BlindingSpark] = "a Dazzled 6",
        [Base.Spell.BlindingRay] = "a Dazzled 6, b Dazzled 4",
        [Base.Spell.BlindingStorm] = "a Dazzled 6, b Dazzled 4, c Dazzled 6",
        [Base.Spell.SleepSpores] = "a Asleep",
        [Base.Spell.ThornTrap] = "trap 1",
        [Base.Spell.RemoveTrapDK] = "no trap",
        [Base.Spell.Fungification] = "a -60",
        [Base.Spell.Teleporter] = "a moved to 10",
        [Base.Spell.HealingDC] = "Drirr +60",
        [Base.Spell.QuickWithdrawal] = "Retreat",
        [Base.Spell.GoddessWrath] = "a gone",
        [Base.Spell.Irritation] = "a Irritated",
        [Base.Spell.Berserk] = "Drirr -10 Berserk 6",
        [Base.Spell.BanishDemon] = "d gone",
        [Base.Spell.BanishDemons] = "d gone",
        [Base.Spell.DemonExodus] = "d gone",
        [Base.Spell.SmallFireball] = "a -8",
        [Base.Spell.MagicShield] = "Drirr shield 50 % 5 h",
        [Base.Spell.HealingD] = "Drirr +40",
        [Base.Spell.Boasting] = "a courage -22",
        [Base.Spell.Shock] = "a courage -22, b courage -17",
        [Base.Spell.Panic] = "a courage -22, b courage -17, c courage -22",
        [Base.Spell.Fireball] = "a -11",
        [Base.Spell.LightningStrike] = "a -16",
        [Base.Spell.FireRain] = "a -11, b -6",
        [Base.Spell.Thunderbolt] = "a -18, b -10",
        [Base.Spell.FireHail] = "a -10, b -6, c -10",
        [Base.Spell.Thunderstorm] = "a -20, b -12, c -20",
        [Base.Spell.LightningTrap] = "trap 1",
        [Base.Spell.BigLightningTrap] = "a -15, b -9, traps 6",
        [Base.Spell.LightningMine] = "trap 1",
        [Base.Spell.BigLightningMine] = "a -21, b -12, traps 4",
        [Base.Spell.StealLife] = "Tom +30, a -30",
        [Base.Spell.StealMagic] = "Tom +15 SP, a -15 SP",
        [Base.Spell.PersonalProtection] = "Tom shield 50 % 5 h",
        [Base.Spell.KamulosGaze] = "a gone",
        [Base.Spell.RemoveTrapKK] = "no trap"
    };

    static readonly Dictionary<Base.Spell, string> ByAMonster = new()
    {
        [Base.Spell.ZombiePanic] = "Tom Panicking",
        [Base.Spell.ZombiePoisonBreeze] = "Tom Poisoned",
        [Base.Spell.ZombieIrritation] = "Tom Irritated",
        [Base.Spell.ZombiePlagueBreeze] = "Tom Ill"
    };

    static readonly Dictionary<Base.Spell, string> OnTheMap = new()
    {
        [Base.Spell.LightHealing] = "Drirr +25",
        [Base.Spell.HealIntoxication] = "Drirr cured of Intoxicated",
        [Base.Spell.HealBlindness] = "Drirr cured of Blind",
        [Base.Spell.HealPoisoning] = "Drirr cured of Poisoned",
        [Base.Spell.Light] = "light 50 % 50 h",
        [Base.Spell.Regeneration] = "Drirr +100 cured of Poisoned, Ill, Intoxicated, Blind, Insane",
        [Base.Spell.MapView] = "map",
        [Base.Spell.Lifebringer] = "Tom +100 cured of Ill, Drirr +100 cured of Poisoned, Ill, Intoxicated, Blind, Insane",
        [Base.Spell.HealingDC] = "Drirr +60",
        [Base.Spell.Recuperation] = "Tom +160 +60 SP, Drirr +160 cured of Exhausted, rested",
        [Base.Spell.HealingD] = "Drirr +40"
    };

    static readonly SortedDictionary<int, (string Where, string Expected, string Measured, int Cost, int Level)> Results = [];

    static void Compare(Base.Spell spell, string where, string expected, string measured, SpellData data)
    {
        lock (Results)
        {
            Results[(int)spell * 2 + (where == "map" ? 1 : 0)] = (where, expected, measured, data.Cost, data.LevelRequirement);
            if (Environment.GetEnvironmentVariable("ALBION_SPELL_TABLE") is { } file)
                File.WriteAllLines(file, Results.Select(x => string.Join('\t', (Base.Spell)(x.Key / 2), x.Value.Where, x.Value.Cost, x.Value.Level, x.Value.Expected, x.Value.Measured)));
        }

        Assert.Equal(expected, measured);
    }

    static string Join(IEnumerable<string> parts) => string.Join(", ", parts.Where(x => x != ""));
    static string Number(int change, string unit = "") => change == 0 ? "" : change.ToString(" +0; -0", CultureInfo.InvariantCulture) + unit;

    static string EffectsOf(TestFight fight, ICombatParticipant x) => string.Concat(Enum.GetValues<CombatEffect>()
        .Where(y => fight.Battle.GetRoundsLeft(x, y) > 0)
        .Select(y => $" {y} {fight.Battle.GetRoundsLeft(x, y) + 1}")); // The first round is over

    static TestFight BuildFight(Base.Spell spell)
    {
        var fight = new TestFight("Drirr");
        fight.Place("Tom", 21);
        fight.Place("Drirr", 23);
        foreach (var name in new[] { "Tom", "Drirr" })
            fight.Change(name, x => (x.Combat.LifePoints.Current, x.Combat.LifePoints.Max) = (40, 200));
        fight.Change("Tom", x => (x.Attributes.Speed.Current, x.Attributes.MagicTalent.Current) = (90, Talent));

        bool needsDemon = SpellRule.Get(spell).Only != SpellRule.Get(Base.Spell.Fireball).Only;
        if (needsDemon)
            fight.Start((Skrinn1, WeakTile), (Fear1, ToughTile), (Skrinn1, OtherRowTile));
        else
            fight.Start((Skrinn1, WeakTile), (Skrinn1, ToughTile), (Skrinn1, OtherRowTile));

        foreach (int tile in new[] { WeakTile, ToughTile, OtherRowTile })
        {
            fight.Change(tile, x =>
            {
                (x.Combat.LifePoints.Current, x.Combat.LifePoints.Max) = (200, 200);
                (x.Magic.SpellPoints.Current, x.Magic.SpellPoints.Max, x.Magic.SpellClasses) = (100, 100, 0);
                x.Attributes.MagicResistance.Current = (ushort)(tile == ToughTile && !needsDemon ? 20 : 0);
                x.Magic.KnownSpells.Clear();
                (x.Combat.BaseAttack, x.Morale) = (0, 101); // They don't do anything
            });
        }

        return fight;
    }

    [GameDataTheory]
    [MemberData(nameof(Fights))]
    public void InAFightTest(int number)
    {
        var spell = (Base.Spell)number;
        var fight = BuildFight(spell);
        var data = fight.Game.Assets.LoadSpell(spell);
        var rule = SpellRule.Get(spell);
        int target = (data.Targets & SpellTargets.Party) != 0 ? 23
            : rule.Only != SpellRule.Get(Base.Spell.Fireball).Only ? ToughTile
            : WeakTile;

        if (rule.Kind is SpellKind.Trap or SpellKind.RemoveTrap && !SpellRule.IsForRowOfSquares(spell))
            target = 13; // Nobody is there
        if (rule.Kind == SpellKind.RemoveTrap)
            fight.Cast("Tom", Base.Spell.ThornTrap, Strength, target);

        var monsters = new[] { WeakTile, ToughTile, OtherRowTile }.Select(x => (Tile: x, Monster: fight.Monster(x))).ToList();
        int traps = CountTraps(fight);
        var life = new[] { "Tom", "Drirr" }.ToDictionary(x => x, fight.LifePoints);
        fight.Cast("Tom", spell, Strength, target, 10);

        IEnumerable<string> Changes()
        {
            foreach (var name in new[] { "Tom", "Drirr" })
            {
                var id = new PartyMemberId(Config.AssetType.PartyMember, fight.Sheet(name).Id.Id);
                int hours = fight.Game.State.GetActiveSpellHours(id, 1);
                Assert.Equal((hours, fight.Game.State.GetActiveSpellPct(id, 1)), (fight.Game.State.GetActiveSpellHours(id, 2), fight.Game.State.GetActiveSpellPct(id, 2)));
                var member = fight.Battle.Mobs.First(x => x.SheetId == fight.Sheet(name).Id);
                var text = Number(fight.LifePoints(name) - life[name])
                    + (name == "Tom" ? Number(fight.Sheet(name).Magic.SpellPoints.Current - 1000 + data.Cost, " SP") : "")
                    + EffectsOf(fight, member)
                    + (hours > 0 ? $" shield {fight.Game.State.GetActiveSpellPct(id, 1)} % {hours} h" : "");
                yield return text == "" ? "" : name + text;
            }

            foreach (var (tile, monster) in monsters)
            {
                var name = monster.SheetId == Base.MonsterSheet.Fear1 ? "d" : tile switch { WeakTile => "a", ToughTile => "b", _ => "c" };
                int place = Enumerable.Range(0, CombatGrid.Size).Where(x => fight.Monster(x) == monster).DefaultIfEmpty(-1).Single();
                if (place < 0 && fight.Result != CombatResult.Retreat)
                {
                    yield return name + " gone";
                    continue;
                }

                var sheet = monster.Sheet;
                var text = Number(sheet.Combat.LifePoints.Current - 200)
                    + Number(sheet.Magic.SpellPoints.Current - 100, " SP")
                    + EffectsOf(fight, monster)
                    + (sheet.Combat.Conditions == 0 ? "" : " " + sheet.Combat.Conditions)
                    + (sheet.Morale == 101 ? "" : " courage" + Number(sheet.Morale - 101))
                    + (place == tile || place < 0 ? "" : $" moved to {place}");
                yield return text == "" ? "" : name + text;
            }

            if (CountTraps(fight) is var count && count != traps)
                yield return count == 0 ? "no trap" : count == 1 ? "trap 1" : $"traps {count}";
            if (fight.Battle.IsLifeVisible)
                yield return "life visible";
            if (fight.Result is { } result)
                yield return result.ToString();
        }

        Compare(spell, "fight", InAFight[spell], Join(Changes()), data);
        Assert.Equal(1000 - data.Cost + (spell == Base.Spell.StealMagic ? 15 : 0), fight.Sheet("Tom").Magic.SpellPoints.Current); // G5
        Assert.Equal(Strength * 100 + 4 * Talent, fight.Sheet("Tom").Magic.SpellStrengths[spell]); // G3
    }

    static int CountTraps(TestFight fight) => Enumerable.Range(0, CombatGrid.Size).Count(fight.Battle.HasTrap);

    public static TheoryData<int> Fights() => Numbers(InAFight.Keys);
    public static TheoryData<int> Maps() => Numbers(OnTheMap.Keys);
    public static TheoryData<int> Zombies() => Numbers(ByAMonster.Keys);
    static TheoryData<int> Numbers(IEnumerable<Base.Spell> spells)
    {
        var result = new TheoryData<int>();
        foreach (var spell in spells)
            result.Add((int)spell);
        return result;
    }

    [GameDataTheory]
    [MemberData(nameof(Zombies))]
    public void ByAMonsterTest(int number)
    {
        var spell = (Base.Spell)number;
        var fight = new TestFight();
        fight.Start((Plague1, WeakTile));
        fight.Change(WeakTile, x =>
        {
            x.Magic.KnownSpells.Clear();
            x.Magic.KnownSpells.Add(spell);
            x.Magic.SpellStrengths[spell] = Strength * 100;
            x.Magic.SpellPoints.Current = 1;
        });
        fight.Dice.Tactics.Enqueue(0);
        fight.Round();
        Compare(spell, "monster", ByAMonster[spell], "Tom " + fight.Conditions("Tom"), fight.Game.Assets.LoadSpell(spell));
    }

    [GameDataTheory]
    [MemberData(nameof(Maps))]
    public void OnTheMapTest(int number)
    {
        const PlayerConditions all = PlayerConditions.Poisoned | PlayerConditions.Ill | PlayerConditions.Intoxicated | PlayerConditions.Blind | PlayerConditions.Insane;
        var spell = (Base.Spell)number;
        var game = new HeadlessGame();
        game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
        game.Do("add_party_member PartyMember.Drirr");
        game.Do(new LoadMapEvent(Base.Map.Jirinaar));
        CharacterSheet Sheet(string name) => (CharacterSheet)game.State.GetSheet(Enum.Parse<Base.PartySheet>(name));
        var data = game.Assets.LoadSpell(spell);
        if (spell == Base.Spell.Recuperation)
            for (int hour = 0; hour < 9; hour++)
                game.State.Receive(HourElapsedEvent.Instance, null);

        foreach (var name in new[] { "Tom", "Drirr" })
        {
            var x = Sheet(name);
            (x.Combat.LifePoints.Current, x.Combat.LifePoints.Max) = (40, 200);
            x.Combat.Conditions = name == "Tom" ? PlayerConditions.Ill : all;
            foreach (var attribute in x.Attributes.Enumerate())
                attribute.Current = 0;
            game.Exchange.Raise(new Game.Events.Inventory.InventoryChangedEvent(new InventoryId(x.Id)), null);
        }

        if (spell == Base.Spell.Recuperation)
            game.Do("change_status PartyMember.Drirr Exhausted SetToMaximum");

        var tom = Sheet("Tom");
        tom.Magic.SpellClasses = SpellClasses.DjiKas;
        (tom.Magic.SpellPoints.Current, tom.Magic.SpellPoints.Max) = (150, 200);
        tom.Attributes.MagicTalent.Current = Talent;
        tom.Magic.SpellStrengths[spell] = Strength * 100;
        tom.Inventory.Slots[0].Set(Base.Item.TriifalaiSeed, 1);
        game.Exchange.Raise(new Game.Events.Inventory.InventoryChangedEvent(new InventoryId(tom.Id)), null);
        var conditions = new[] { "Tom", "Drirr" }.ToDictionary(x => x, x => Sheet(x).Combat.Conditions);
        bool isMapShown = false;
        var recorder = new Api.Eventing.AdHocComponent("map", x => x.On<Game.Entities.Map3D.ShowAutomapEvent>(_ => isMapShown = true));
        game.Exchange.Attach(recorder);
        var life = new[] { "Tom", "Drirr" }.ToDictionary(x => x, x => Sheet(x).Combat.LifePoints.Current);
        int before = tom.Magic.SpellPoints.Current;
        game.Do(new CastPartySpellEvent(Base.PartyMember.Tom, spell, Base.PartyMember.Drirr));

        IEnumerable<string> Changes()
        {
            foreach (var name in new[] { "Tom", "Drirr" })
            {
                var x = Sheet(name);
                var cured = conditions[name] & ~x.Combat.Conditions;
                var text = Number(x.Combat.LifePoints.Current - life[name])
                    + (name == "Tom" ? Number(x.Magic.SpellPoints.Current - before + data.Cost, " SP") : "")
                    + (cured == 0 ? "" : " cured of " + cured);
                yield return text == "" ? "" : name + text;
            }

            if (game.State.AmbientLightSpellPct > 0)
                yield return $"light {game.State.AmbientLightSpellPct} % {CountHoursOfLight(game)} h";
            if (isMapShown)
                yield return "map";
            if (spell == Base.Spell.Recuperation && game.State.HoursSinceResting == 0)
                yield return "rested";
        }

        Compare(spell, "map", OnTheMap[spell], Join(Changes()), data);
        Assert.Equal(Strength * 100 + 4 * Talent, tom.Magic.SpellStrengths[spell]);
    }

    static int CountHoursOfLight(HeadlessGame game)
    {
        int hours = 0;
        for (; game.State.AmbientLightSpellPct > 0; hours++)
            game.Do("modify_hours AddAmount 1");
        return hours;
    }

    [GameDataFact]
    public void TheTableIsCompleteTest()
    {
        var game = new HeadlessGame();
        var all = InAFight.Keys.Concat(OnTheMap.Keys).Concat(ByAMonster.Keys).Distinct().Select(x => (SpellId)x).OrderBy(x => x.Id);
        Assert.Equal(SpellRule.All.OrderBy(x => x.Id), all);

        // No monster knows a spell that was never finished
        var used = Enum.GetValues<Base.MonsterSheet>().SelectMany(x => game.Assets.LoadSheet(x).Magic.KnownSpells);
        Assert.All(used, x => Assert.NotNull(SpellRule.Get(x)));
    }
}
