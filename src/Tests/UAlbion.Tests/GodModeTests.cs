using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Magic;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>With god mode nobody of the party loses life or is harmed in another way, whatever does it. Each way with it and without it</summary>
[Collection(GameDataCollection.Name)]
public class GodModeTests
{
    static void SetGodMode(HeadlessGame game, bool isOn) => V.User.Debug.GodMode.Write(game.Exchange.Resolve<ISettings>(), isOn);

    static WildernessPlayer Player(bool isGod)
    {
        var player = new WildernessPlayer("Drirr", "Sira");
        Refresh(player);
        SetGodMode(player.Game, isGod);
        return player;
    }

    static readonly string[] Names = ["Tom", "Drirr", "Sira"];

    static void Refresh(WildernessPlayer player)
    {
        foreach (var name in Names)
            player.Change(name, x => (x.Combat.LifePoints.Current, x.Combat.LifePoints.Max, x.Combat.Conditions) = (90, 100, 0));
        player.Numbers.Clear();
    }

    static List<(int, int, PlayerConditions)> State(WildernessPlayer player)
        => Names.Select(x => (player.Life(x), (int)player[x].Combat.LifePoints.Max, player.Conditions(x))).ToList();

    /// <summary>All traps, fires, falls, hot days and so on that are in the data of the game</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void EverythingOnTheMaps(bool isGod)
    {
        var player = Player(isGod);
        var assets = player.Game.Exchange.Resolve<IAssetManager>();
        var sets = AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet).Select(x => (Id: x, Set: (IEventSet)assets.LoadEventSet(x)))
            .Concat(AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (Id: x, Set: (IEventSet)assets.LoadMap(x))));

        var healthy = State(player);
        var (harmful, harmed, tried) = (new HashSet<string>(), new List<string>(), new HashSet<string>());
        foreach ((AssetId id, IEventSet set) in sets.Where(x => x.Set?.Events != null))
        {
            foreach (var e in set.Events.Select(x => x.Event))
            {
                bool isOne = e is TrapEvent or ChangeStatusEvent or DataChangeEvent { ChangeProperty: ChangeProperty.Health or ChangeProperty.MaxHealth };
                if (!isOne || !tried.Add(e.ToString()))
                    continue;

                Refresh(player);
                player.Game.Do(e);
                bool isHarmed = State(player).Zip(healthy).Any(x => x.First.Item1 < x.Second.Item1 || x.First.Item2 < x.Second.Item2 || (x.First.Item3 & ~PlayerConditions.Exhausted) != 0);
                if (isHarmed || player.Numbers.Any(x => x.Amount < 0))
                    harmed.Add($"{id} {e}");
                harmful.Add(e.GetType().Name);
            }
        }

        Assert.Equal(3, harmful.Count);
        if (isGod)
            Assert.True(harmed.Count == 0, string.Join("\n", harmed));
        else
            Assert.True(harmed.Count > 35, $"{harmed.Count}\n" + string.Join("\n", harmed)); // So the test would see it
    }

    public static TheoryData<string> Ways { get; } =
    [
        "change Target.Everyone Health SubtractAmount 30",
        "change Target.Everyone Health SubtractPercentage 50",
        "change Target.Everyone Health SetAmount 5",
        "change Target.Everyone Health SetToMinimum 0",
        "change Target.Everyone MaxHealth SetAmount 20",
        "change Target.Everyone MaxHealth SubtractAmount 50",
        "change_status Target.Everyone Unconscious SetToMaximum",
        "change_status Target.Everyone Poisoned AddAmount 1",
        "change_status Target.Everyone Blind Toggle",
        "change_status Target.Everyone Insane SetToMaximum",
        "trap 1 3 Party 0 60",
        "trap 255 3 Party 0 10000",
        "trap 7 3 Leader 0 0"
    ];

    [GameDataTheory]
    [MemberData(nameof(Ways))]
    public void EveryOperation(string what)
    {
        foreach (bool isGod in new[] { false, true })
        {
            var player = Player(isGod);
            var before = State(player);
            player.Game.Do(what);
            Assert.Equal(isGod, before.SequenceEqual(State(player)));
            if (isGod)
                Assert.Empty(player.Numbers); // Nothing is shown that didn't happen
        }
    }

    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void PoisonAndNoSleep(bool isGod)
    {
        var player = Player(isGod);
        player.Change("Tom", x => x.Combat.Conditions = PlayerConditions.Poisoned); // From before. It stays until somebody cures it
        player.Dice.Other = 4;
        player.Hour();
        Assert.Equal((isGod ? 90 : 86, PlayerConditions.Poisoned), (player.Life("Tom"), player.Conditions("Tom")));

        player.Change("Tom", x => x.Combat.Conditions = 0);
        player.Hours(60);
        Assert.Equal(PlayerConditions.Exhausted, player.Conditions("Drirr")); // He gets tired all the same
        Assert.Equal(isGod, player.Life("Drirr") == 90);
    }

    [GameDataFact]
    public void HealingAndCuresStay()
    {
        var player = Player(true);
        player.Change("Tom", x => x.Combat.Conditions = PlayerConditions.Poisoned | PlayerConditions.Blind);
        player.Game.Do("change_status PartyMember.Tom Poisoned SetToMinimum");
        player.Game.Do("change_status PartyMember.Tom Blind SubtractAmount 1");
        player.Game.Do("change PartyMember.Tom Health AddAmount 7");
        Assert.Equal((97, (PlayerConditions)0), (player.Life("Tom"), player.Conditions("Tom")));
        Assert.Equal([new LifePointsChangedEvent(Base.PartyMember.Tom, 7)], player.Numbers);

        player.Change("Tom", x => (x.Combat.LifePoints.Current, x.Combat.Conditions) = (0, PlayerConditions.Unconscious)); // An event of the story that brings somebody back with ten points
        player.Game.Do("change PartyMember.Tom Health SetAmount 10");
        Assert.Equal((10, (PlayerConditions)0), (player.Life("Tom"), player.Conditions("Tom")));
    }

    /// <summary>Only the party is meant, not somebody who is not in it</summary>
    [GameDataFact]
    public void OthersAreNotProtected()
    {
        var player = Player(true);
        var siobhan = (CharacterSheet)player.Game.State.GetSheet(Base.PartySheet.Siobhan);
        int before = siobhan.Combat.LifePoints.Current;
        player.Game.Do("change PartyMember.Siobhan Health SubtractAmount 1");
        Assert.Equal(before - 1, siobhan.Combat.LifePoints.Current);
    }

    /// <summary>In the scene on the fourth level of the Drinno somebody is struck down and the others talk about it</summary>
    [GameDataFact]
    public void TheSceneGoesOn()
    {
        var player = Player(true);
        var assets = player.Game.Exchange.Resolve<IAssetManager>();
        bool IsScene(AssetId map, IEventNode x) => x.Event is TrapEvent trap && GameState.IsScene(map, trap);
        var scenes = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).SelectMany(x => ((IEventSet)assets.LoadMap(x))?.Events.Where(y => IsScene(x, y)) ?? []).ToList();
        var scene = Assert.Single(scenes); // No other trap is taken for it
        player.Game.Do(scene.Event);
        Assert.Equal(90, player.Life("Drirr")); // Somewhere else it is a trap
        player.Game.Do(new LoadMapEvent(Base.Map.Drinno4));
        player.Game.Do(scene.Event);
        Assert.Equal((0, PlayerConditions.Unconscious), (player.Life("Drirr"), player.Conditions("Drirr")));
        Assert.Equal((90, 90), (player.Life("Tom"), player.Life("Sira")));
    }

    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASpellCostsLifeAllTheSame(bool isGod)
    {
        var player = Player(isGod);
        player.Change("Sira", x =>
        {
            x.Magic.KnownSpells.Add(Base.Spell.LightHealing);
            (x.Magic.SpellPoints.Current, x.Magic.SpellPoints.Max, x.Magic.SpellStrengths[Base.Spell.LightHealing]) = (2, 100, 5000);
            (x.Attributes.Stamina.Current, x.Attributes.MagicTalent.Current) = (0, 25);
            x.Inventory.Slots[0].Set(Base.Item.TriifalaiSeed, 5);
        });
        player.Game.Do(new CastPartySpellEvent(Base.PartyMember.Sira, Base.Spell.LightHealing, Base.PartyMember.Tom));
        Assert.Equal((0, 84), (player["Sira"].Magic.SpellPoints.Current, player.Life("Sira"))); // Three points are missing, each costs two life points
    }

    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASpellInAFightCostsLifeAllTheSame(bool isGod)
    {
        var fight = new TestFight("Sira");
        SetGodMode(fight.Game, isGod);
        fight.Start((Base.MonsterSheet.Skrinn1, 0));
        fight.Change(0, x => (x.Magic.SpellClasses, x.Combat.BaseAttack) = (0, 0));
        fight.Change("Sira", x =>
        {
            x.Magic.KnownSpells.Add(Base.Spell.LightHealing);
            (x.Magic.SpellPoints.Current, x.Magic.SpellPoints.Max, x.Magic.SpellStrengths[Base.Spell.LightHealing]) = (2, 100, 5000);
            x.Inventory.Slots[0].Set(Base.Item.TriifalaiSeed, 5);
        });
        fight.Do(new QueueCombatActionEvent(fight.Sheet("Sira").Id, CombatAction.CastSpell, fight.TileOf("Tom"), Base.Spell.LightHealing));
        fight.Round();
        Assert.Equal((0, 94), (fight.Sheet("Sira").Magic.SpellPoints.Current, fight.LifePoints("Sira")));
    }

    /// <summary>Blows, what some monsters do on top of them, and spells. Of a spell that only lasts some rounds nobody is protected</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fights(bool isGod)
    {
        var fight = new TestFight("Drirr");
        SetGodMode(fight.Game, isGod);
        fight.Place("Drirr", 29);
        fight.Start((Base.MonsterSheet.Warniak1, 12));
        fight.Change(12, x => (x.UnkownC, x.Skills.CloseCombat.Current) = (5, 100));
        fight.Dice.Other = 1;
        fight.Dice.Percent.Enqueue(10);
        int texts = fight.Texts.Count;
        fight.Round();
        Assert.Equal((isGod ? 100 : 90, isGod ? PlayerConditions.None : PlayerConditions.Poisoned), (fight.LifePoints("Tom"), fight.Conditions("Tom")));

        foreach (var spell in new[] { Base.Spell.Fireball, Base.Spell.KamulosGaze, Base.Spell.ThornSnare })
        {
            var second = new TestFight("Drirr");
            SetGodMode(second.Game, isGod);
            second.Start((Base.MonsterSheet.Magician1, 0));
            second.Change(0, x =>
            {
                x.Magic.KnownSpells.Clear();
                x.Magic.KnownSpells.Add(spell);
                x.Magic.SpellStrengths[spell] = 10000;
                (x.Magic.SpellPoints.Current, x.Magic.SpellPoints.Max, x.UnkownC) = (500, 500, 1);
            });
            second.Dice.Tactics.Enqueue(0);
            second.Round();
            bool isHarmed = new[] { "Tom", "Drirr" }.Any(x => second.LifePoints(x) < 100 || second.Conditions(x) != 0) || second.Shown.OfType<CombatDestroyedEvent>().Any();
            Assert.True(isHarmed == !isGod, $"{spell} {isHarmed}");
        }
    }

    // ------------------------------------------------------------------ the next way

    static readonly Regex Writing = new(
        @"LifePoints\.(Current|Max)\b(?![^;]*=>)[^;=!<>]*(?<![=!<>])=(?![=>])|LifePoints\.(Current|Max)\s*(\+\+|--|[-+*/]=)|LifePoints\.Apply\w*\(|=\s*[\w.()]*\.LifePoints\s*;|LifePoints\s*=(?![=>])|\.Conditions\s*[|&^]?=(?![=>])|new PayWithLifeEvent\(", RegexOptions.Compiled);

    /// <summary>
    /// Whoever writes life points or conditions directly goes past god mode. These places may: the one where everything is decided, those of the
    /// monsters in a fight, and the files. Everybody else raises an event (change, change_status, heal). The price of a spell is the exception
    /// </summary>
    static readonly Dictionary<string, int> Allowed = new()
    {
        ["Game/State/SheetApplier.cs"] = 10,
        ["Game/State/Player/EffectiveSheetCalculator.cs"] = 1, // A copy
        ["Game/State/Player/InterpolatedCombat.cs"] = 1,
        ["Game/Combat/Battle.State.cs"] = 4, // Monsters
        ["Game/Combat/Battle.Magic.cs"] = 3, // Monsters, somebody who steals life, and the price
        ["Game/Combat/MonsterFactory.cs"] = 1, // Monsters
        ["Game/Magic/FieldMagic.cs"] = 1, // The price
        ["Game/Gui/Inventory/InventorySummaryPage.cs"] = 1, // Only shows them
        ["Formats/Assets/Sheets/CharacterSheet.cs"] = 2, // Read from a file
        ["Formats/Assets/Sheets/CombatAttributes.cs"] = 1, // A copy
    };

    static Dictionary<string, int> FindWriters(IEnumerable<(string Name, string Text)> files)
        => files.Select(x => (x.Name, Count: Writing.Count(Regex.Replace(x.Text, @"//[^\r\n]*", "")))).Where(x => x.Count > 0).ToDictionary(x => x.Name, x => x.Count);

    [Fact]
    public void NobodyGoesPastIt()
    {
        var src = Path.Combine(ConfigUtil.FindBasePath(new UAlbion.Api.FileSystem(Directory.GetCurrentDirectory())) ?? "", "src");
        if (!Directory.Exists(Path.Combine(src, "Game", "State")))
            return; // Only the program is there

        var files = new[] { "Api", "Config", "Core", "Core.Veldrid", "Formats", "Game", "Game.Veldrid", "UAlbion" }
            .Select(x => Path.Combine(src, x)).Where(Directory.Exists)
            .SelectMany(x => Directory.EnumerateFiles(x, "*.cs", SearchOption.AllDirectories))
            .Select(x => (Name: Path.GetRelativePath(src, x).Replace('\\', '/'), Path: x))
            .Where(x => !x.Name.Contains("/obj/", StringComparison.Ordinal) && !x.Name.Contains("/bin/", StringComparison.Ordinal))
            .Select(x => (x.Name, File.ReadAllText(x.Path)));

        static string Show(Dictionary<string, int> x) => string.Join("\n", x.OrderBy(y => y.Key, StringComparer.Ordinal).Select(y => $"{y.Key} {y.Value}"));
        Assert.Equal(Show(Allowed), Show(FindWriters(files)));
    }

    [Theory]
    [InlineData("sheet.Combat.LifePoints.Current = 0;", 1)]
    [InlineData("x.Combat.LifePoints.Current -= 5;", 1)]
    [InlineData("x.Combat.LifePoints.Current--;", 1)]
    [InlineData("(x.Combat.LifePoints.Current, x.Combat.LifePoints.Max) = (1, 2);", 1)]
    [InlineData("x.Combat.LifePoints.Apply(operation, 5, 0);", 1)]
    [InlineData("x.Combat.Conditions |= PlayerConditions.Poisoned;", 1)]
    [InlineData("x.Combat.Conditions = 0;", 1)]
    [InlineData("var life = x.Combat.LifePoints; life.Current = 0;", 1)] // Under another name
    [InlineData("if (x.Combat.LifePoints.Current == 0 || x.Combat.LifePoints.Current <= 5) y = 3;", 0)]
    [InlineData("int life = x.Combat.LifePoints.Current; bool b = (x.Combat.Conditions & y) != 0;", 0)]
    [InlineData("// x.Combat.LifePoints.Current = 0;", 0)]
    public void ANewWayIsFound(string code, int expected) => Assert.Equal(expected, FindWriters([("x", code)]).GetValueOrDefault("x"));
}
