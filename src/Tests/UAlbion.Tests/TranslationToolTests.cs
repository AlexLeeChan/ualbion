using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Text;
using UAlbion.Tools.Translation;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The tool for translators, with invented texts</summary>
[Collection(GameDataCollection.Name)]
public class TranslationToolTests
{
    static TranslationBlock Block(string key, string original, string translation, params string[] notes) => new() { Keys = [key], Original = original, Translation = translation, Notes = [.. notes] };
    static GameText Text(string key, string original, params string[] context) => new(key, "01_test", original, context, true);

    static readonly Checker Checker = new(new CheckerSettings(
        x => x < 128 || "áčďéěíňóřšťúůýžÁČĎÉĚÍŇÓŘŠŤÚŮÝŽ„“‚‘–…".Contains(x, StringComparison.Ordinal),
        x => x.Length * 5,
        new Dictionary<string, string> { ["guild"] = "cech|gild" }));

    static string Rules(string original, string translation, string key = "map.300.1") =>
        string.Join(' ', Checker.Check(Block(key, original, translation)).Select(x => (x.Severity == Severity.Error ? "!" : "") + x.Rule).Distinct());

    [Fact]
    public void FileRoundTripTest()
    {
        TranslationBlock[] blocks =
        [
            new() { Keys = ["map.1.2", "map.1.3"], Context = ["a [b]", "EN c"], Original = " x{INK 001} \"y\" \\n\nz ", Translation = "[„ž“]", Notes = ["d"] },
            Block("system.7", "CZ", "")
        ];

        var w = new StringWriter();
        TranslationFile.Write(w, ["header"], blocks);
        var lines = w.ToString().Split(Environment.NewLine);
        Assert.Equal("# header", lines[0]);
        var read = TranslationFile.Parse(lines, "test");
        var again = new StringWriter();
        TranslationFile.Write(again, ["header"], read);
        Assert.Equal(w.ToString(), again.ToString());
        Assert.Equal(blocks[0].Original, read[0].Original);
        Assert.Equal(blocks[0].Keys, read[0].Keys);
        Assert.Equal("[„ž“]", read[0].Translation);
        Assert.Equal("", TranslationFile.Parse(["[a.1]", "EN x", "CZ"], "test")[0].Translation); // An editor took the space away
    }

    [Theory]
    [InlineData("EN x")]
    [InlineData("[a.1]", "EN x", "CZ a", "b")] // A line break in the text
    [InlineData("[a.1]", "[b.1 a.1]")]
    [InlineData("[]")]
    [InlineData("[a.1")]
    public void BrokenFileTest(params string[] lines) => Assert.Throws<FormatException>(() => TranslationFile.Parse(lines, "test"));

    [Fact]
    public void MergeKeepsTheWorkTest()
    {
        TranslationBlock[] old =
        [
            new() { Keys = ["map.1.1", "map.1.2", "map.1.9"], Original = "door", Translation = "dveře", Notes = ["n"] },
            Block("map.1.4", "old", "starý"),
            Block("map.1.5", "old", "")
        ];

        var blocks = TranslationFile.Merge([Text("map.1.1", "door", "a"), Text("map.1.2", "door", "b"), Text("map.1.3", "door"), Text("map.1.4", "new"), Text("map.1.5", "new")], old);
        Assert.Equal(["map.1.1 map.1.2", "map.1.3", "map.1.4", "map.1.5"], blocks.Select(x => string.Join(' ', x.Keys)));
        Assert.Equal(["dveře", "", "starý", ""], blocks.Select(x => x.Translation));
        Assert.Equal(["a", "b"], blocks[0].Context);
        Assert.Equal(["n"], blocks[0].Notes);
        Assert.Contains("old", Assert.Single(blocks[2].Notes), StringComparison.Ordinal);
        Assert.Empty(blocks[3].Notes);

        // Once more changes nothing
        var again = TranslationFile.Merge([Text("map.1.1", "door"), Text("map.1.4", "new")], blocks);
        Assert.Single(again[1].Notes);
    }

    [Theory]
    [InlineData("A door.", "Dveře.", "")]
    [InlineData("A door.", " ", "missing")]
    [InlineData("{INK 001}A {NAME} door", "{INK 001}Dveře {NAME}", "")]
    [InlineData("{INK 001}A {SUBJ}{NAME} door", "{INK 001}Dveře {SUBJ}{NAME}", "")]
    [InlineData("{INK 001}A door", "Dveře", "!codes")]
    [InlineData("A door", "{INK 001}Dveře", "!codes")]
    [InlineData("{INK 001}A door", "{INK 002}Dveře", "!codes")]
    [InlineData("{INK 001}A door", "{INK 001Dveře", "!codes")]
    [InlineData("{INK 001}A door", "}Dveře{", "!codes")]
    [InlineData("{SUBJ}{NAME} and {HIS } door", "{SUBJ}{NAME} a {GEND jeho|její|jeho} dveře", "")] // The pronoun can go
    // Genders and who is who
    [InlineData("{SUBJ}{NAME} opened it", "{SUBJ}{NAME} to {GEND otevřel}", "!gender")]
    [InlineData("{SUBJ}{NAME} opened it", "{SUBJ}{NAME} to {GEND otevřel|otevřela}", "!gender")]
    [InlineData("{SUBJ}{NAME} opened it", "{SUBJ}{NAME} to {GEND otevřel|otevřela|otevřelo|x}", "!gender")]
    [InlineData("{SUBJ}{NAME} opened it", "{SUBJ}{NAME} to {GENDotevřel|otevřela|otevřelo}", "!codes")]
    [InlineData("{SUBJ}{NAME} opened it", "{GEND Otevřel|Otevřela|Otevřelo} to {SUBJ}{NAME}", "!gender")]
    [InlineData("%s opened it", "%s to {GEND otevřel|otevřela|otevřelo}", "!gender")]
    [InlineData("{SUBJ}{NAME} opened it", "{SUBJ}{NAME} to otevřel", "gender")]
    [InlineData("{SUBJ}{NAME} opened it", "{SUBJ}{NAME} to otevřel.", "gender")]
    [InlineData("{SUBJ}{NAME} is tired", "{SUBJ}{NAME} je unavený!", "gender")]
    [InlineData("{SUBJ}{NAME} is tired", "{SUBJ}{NAME} má cíl a je {GEND unavený|unavená|unavené}!", "")]
    [InlineData("Tom opened it", "Tom to otevřel", "")] // Everybody knows who he is
    [InlineData("He came to {SUBJ}{NAME}", "Přišel k: {SUBJ}{NAME}", "")]
    [InlineData("{COMB}{NAME} hits {VICT}{NAME}", "{NAME}{COMB} míří na {VICT}{NAME}", "!people")]
    [InlineData("{COMB}{NAME} hits {VICT}{NAME}", "{VICT}{NAME} míří na {COMB}{NAME}", "!people")]
    [InlineData("{COMB}{NAME} hits {VICT}{NAME}", "{COMB}{NAME} míří, cíl: {VICT}{NAME}", "")]
    [InlineData("%s has %d doors", "%s má %d dveří", "")]
    [InlineData("%s has %d doors", "%d dveří má %s", "!codes")]
    [InlineData("%s has %d doors", "%s má dveře", "!codes")]
    [InlineData("a{BLOK010}b{BLOK011}c", "x{BLOK010}y{BLOK011}z", "")]
    [InlineData("a{BLOK010}b{BLOK011}c", "x{BLOK011}y{BLOK010}z", "!codes")]
    [InlineData("a{WORDdoor}{WORDkey} b", "{WORDkey}x{WORDdoor} y", "")]
    [InlineData("a{WORDdoor}{WORDkey} b", "x{WORDdoor} y", "!codes")]
    [InlineData("a{WORDdoor} b", "x{WORDdveře} y", "!codes")]
    [InlineData("a{WORDdoor}{BLOK010}b", "x{BLOK010}y{WORDdoor}", "!keywords")]
    [InlineData("a{WRNR--} b", "x{WRNR--} y", "")]
    [InlineData("a b", "x{WRNR--} y", "!codes")]
    [InlineData("A door", "Дверь", "!letters")]
    [InlineData("\"A door!\"", "„Dveře!“", "")]
    [InlineData("\"A door!\"", "\"Dveře!\"", "quotes")]
    [InlineData("\"A door!\"", "“Dveře!”", "!letters quotes")]
    [InlineData("\"A door!\"", "“Dveře!„", "quotes")]
    [InlineData("\"A door!\"", "„Dveře!", "quotes")]
    [InlineData("A door", "Dveře ", "spaces")]
    [InlineData("A door", "Dveře  a", "spaces")]
    [InlineData("A door.", "Dveře .", "spaces")]
    [InlineData("%s has: {DAMG}!", "%s má : {DAMG}!", "spaces")]
    [InlineData("%s has {DAMG}!", "%s má: {DAMG}!", "")]
    [InlineData("A door ", "Dveře", "")]
    [InlineData(" A door", "Dveře", "spaces")]
    [InlineData("A door", "A door", "untranslated")]
    [InlineData("A door is there", "Tam is dveře", "untranslated")]
    [InlineData("The guild", "Spolek", "glossary")]
    [InlineData("The guild", "V cechu", "")]
    [InlineData("The guilder", "Zlatka", "")]
    public void CheckerTest(string original, string translation, string rules) => Assert.Equal(rules, Rules(original, translation));

    [Fact]
    public void RoomTest()
    {
        Assert.Equal("", Rules("STR", "SÍL", "system.649"));
        Assert.Equal("too long", Rules("STR", "SÍLA!", "system.649"));
        Assert.Equal("", Rules("STRONG", "SÍLA!!", "system.649")); // The original doesn't fit either
        Assert.Equal("", Rules("STR", new string('a', 500))); // Can be scrolled
        string Lines(string text, string context) => string.Join(' ', Checker.Check(new TranslationBlock { Keys = ["map.300.1"], Context = [context], Original = "A door", Translation = text }).Select(x => x.Rule));
        var words = string.Join(' ', Enumerable.Repeat("dveře", 19)); // Six of them in a line
        Assert.Equal("", Lines(words[..(6 * 18 - 1)], "QuickInfo | Examine 1,2"));
        Assert.Equal("too long", Lines(words, "QuickInfo | Examine 1,2"));
        Assert.Equal("", Lines(words, "NoPortrait | Examine 1,2"));
        foreach (var (key, original) in new[] { ("system.667", "Experience points"), ("system.679", "Weight : %d Kg"), ("system.521", "Exit door screen"), ("system.700", "Main menu"), ("system.609", "Unconscious"), ("system.62", "Really?") })
        {
            Assert.Equal("", Rules(original, original[..3].ToUpperInvariant() + (original.Contains('%', StringComparison.Ordinal) ? "%d" : ""), key));
            Assert.Equal("too long", Rules(original, new string('č', key == "system.62" ? 26 * 4 : 40) + (original.Contains('%', StringComparison.Ordinal) ? "%d" : ""), key));
        }

        // One line below the mouse, three for messages, and a value needs room as well
        var twoLines = $"{new string('č', 20)} {new string('č', 20)}";
        Assert.Equal("too long", Rules("Add", twoLines, "system.520"));
        Assert.Equal("", Rules("Add", twoLines, "system.190"));
        Assert.Equal("", Rules("Weight", new string('č', 12), "system.679"));
        Assert.Equal("too long", Rules("Weight%d", new string('č', 12) + "%d", "system.679"));

        // Every text of the original program has a place. The values and names in it count
        Assert.Equal("", Rules("{SUBJ}{NAME} opened it", "{SUBJ}{NAME} " + new string('č', 34) + " " + new string('č', 34), "system.190"));
        Assert.Equal("too long", Rules("{SUBJ}{NAME} opened it", "{SUBJ}{NAME} " + new string('č', 34) + " " + new string('č', 34) + " " + new string('č', 10), "system.190"));
        Assert.Equal("", Rules("Tom", "Tom", "name.PartySheet.1"));
        Assert.Equal("", Rules("door", "dveře|" + new string('a', 40), "word.7")); // Only the first form is shown
        Assert.Equal("too long", Rules("door", new string('a', 40) + "|dveře", "word.7"));
        Assert.Empty(Checker.Check(Block("map.300.1", "Albion", "Albion", "same: a name")));

        // A wrong code of the original may stay, or be the right one at once
        foreach (var code in new[] { "{NAME}", "{NORS}" })
            Assert.Empty(Checker.Check(Block("talk.312.8", "You have {FAT }killed{NAME} them?", $"To jste je {{FAT }}zabili{code}?")));
        Assert.NotEmpty(Checker.Check(Block("talk.312.9", "You have {FAT }killed{NAME} them?", "To jste je {FAT }zabili{NORS}?")));
    }

    /// <summary>What a player reads on a thing or hears from somebody is what he types, and this person has to understand it</summary>
    [Fact]
    public void WhatIsReadTest()
    {
        static TranslationBlock Talk(string key, string who, string original, string translation) => new() { Keys = [key], Context = [who], Original = original, Translation = translation };
        static List<string> Read(params TranslationBlock[] blocks) => Checker.CheckWhatIsRead(blocks, new Dictionary<int, HashSet<string>> { [1] = ["Ada"], [2] = ["Eva"], [3] = ["Ada", "Eva"], [4] = ["Ada"] })
            .Select(x => $"{x.Key} {x.Severity} {x.Message}").ToList();

        // One or many, and each is known by somebody else
        var found = Read(Block("word.1", "berry", "malina|malinu"), Block("word.2", "berries", "bobule|MALINU"));
        Assert.Equal(2, found.Count);
        Assert.StartsWith("word.2 Warning \"berries\" lacks malina, the forms of \"berry\" [word.1]", found[1], StringComparison.Ordinal);
        Assert.StartsWith("word.1 Warning \"berry\" lacks bobule", found[0], StringComparison.Ordinal);
        Assert.Empty(Read(Block("word.1", "berry", "malina|bobule"), Block("word.2", "berries", "bobule|málina"))); // Accents don't count
        Assert.Empty(Read(Block("word.1", "war", "válka"), Block("word.2", "wares", "zboží")));
        Assert.Empty(Read(Block("word.9", "berry", "malina"), Block("word.10", "berries", "bobule"))); // Nobody knows them

        // The name of a thing
        Assert.Contains("the thing \"berries\" [item.7] is called bobule", Assert.Single(Read(Block("word.1", "berry", "malina"), Block("item.7", "berries", "bobule"))), StringComparison.Ordinal);
        Assert.Empty(Read(Block("word.1", "berry", "malina|bobule"), Block("item.7", "berries", "bobule"), Block("item.8", "sword", "meč")));

        // A sentence of somebody who knows it. Another case is enough, a verb with the same stem too
        var word = Block("word.4", "ore", "kovy|kovem");
        Assert.StartsWith("word.4 Note [talk.5.1] says \"ore\" but none of kovy, kovem", Assert.Single(Read(word, Talk("talk.5.1", "Ada (Mine), Ota", "I sell ore.", "Prodávám rudu."))), StringComparison.Ordinal);
        Assert.Empty(Read(word, Talk("talk.5.1", "Eva", "I sell ore.", "Prodávám rudu.")));
        Assert.Empty(Read(word, Talk("talk.5.1", "Ada", "I sell ore.", "Prodávám kovové věci.")));
        Assert.Empty(Read(word, Talk("talk.5.1", "Ada", "More?{WORDore}", "Víc?{WORDore}")));
    }

    [Fact]
    public void WordsTest()
    {
        TranslationBlock[] blocks =
        [
            new() { Keys = ["word.500", "word.700"], Original = "cave", Translation = "Jeskyně|jeskyni" },
            Block("word.501", "caves", "jeskyně"),
            Block("word.502", "door", "dveře"),
            Block("word.503", "key", "klíč||klíče"),
            Block("map.1.1", "cave", "jeskyně")
        ];

        static List<Problem> Words(TranslationBlock[] blocks, params int[] typed) => Checker.CheckWords(blocks, new Dictionary<int, HashSet<string>> { [700] = ["Ada", "Eva"], [501] = ["Eva", "Ota"] }, typed.ToHashSet()).ToList();
        var problems = Words(blocks);
        Assert.Equal(["word.500", "word.503"], problems.Select(x => x.Key));
        Assert.Contains("\"cave\" [word.500] and \"caves\" [word.501]", problems[0].Message, StringComparison.Ordinal);
        Assert.EndsWith("from Eva", problems[0].Message, StringComparison.Ordinal);
        Assert.Equal(Severity.Error, problems[1].Severity);
        Assert.EndsWith("Nobody has an answer to both", Words([Block("word.1", "a", "x"), Block("word.2", "b", "X")])[0].Message, StringComparison.Ordinal);

        // A form that belongs to two words, once only because the accents don't count
        problems = Words([Block("word.1", "a", "krab|kraba"), Block("word.2", "b", "had|hada|KRÁB"), Block("word.3", "c", "kravka|HADA")]);
        Assert.Equal(["word.2", "word.3"], problems.Select(x => x.Key));
        Assert.All(problems, x => Assert.Equal(Severity.Note, x.Severity));

        // Words that are on no list
        problems = Words([Block("word.1", "crab", "krab|kraba"), Block("word.2", "snake", ""), Block("word.3", "cow", "kráva"),
            Block("talk.1.1", "a crab!", "Vidím kraba!"), Block("talk.1.2", "The Crab", "korýš"), Block("talk.1.3", "crabs", "korýši"), Block("map.1.4", "a crab", ""), Block("talk.1.5", "a cow", "skot")], 1, 2);
        Assert.Equal(["Note word.1", "Warning talk.1.2", "Warning word.2"], problems.Select(x => $"{x.Severity} {x.Key}"));
        Assert.Contains("krab, kraba", problems[0].Message, StringComparison.Ordinal);

        var files = ModWriter.Build([.. blocks.Take(3), Block("item.1", "a", "b"), Block("item.2", "a", " "), Block("map.7.12", "a", "c"), Block("name.NpcSheet.4", "a", "d")]);
        Assert.Equal(["MapText/001.json", "MapText/007.json", "items.json", "names.json", "word_forms.json", "words2.json"], files.Keys.Union(["MapText/001.json"]).Order(StringComparer.Ordinal));
        Assert.Equal("Jeskyně", files["words2.json"]["700"]);
        Assert.Equal("jeskyni", files["word_forms.json"]["700"]);
        Assert.Equal("b", Assert.Single(files["items.json"]).Value);
        Assert.Equal("0", Assert.Single(files["items.json"]).Key);
        Assert.Equal("c", files["MapText/007.json"]["12"]);
        Assert.Equal("d", files["names.json"]["NpcSheet.4"]);
    }

    /// <summary>
    /// All texts of the game go through the files and the mod and come back: every one of them is another one in the translation,
    /// and at its place.
    /// </summary>
    [GameDataFact]
    public void WholeGameRoundTripTest()
    {
        var folder = Path.Combine(GameDataFactAttribute.BasePath, "mods", "_TranslationTest");
        try
        {
            var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
            var original = LoadedTexts.Load(assets);
            var texts = new GameTexts(assets);
            Assert.Equal(texts.Texts.Count, texts.Texts.Select(x => x.Key).Distinct().Count());
            Assert.True(texts.Texts.Count(x => x.IsUsed) > 15000);

            // What the export tells about words that can only be typed
            Assert.InRange(texts.TypedWords.Count, 60, 120);
            foreach (var word in texts.Texts.Where(x => x.Key.StartsWith("word.", StringComparison.Ordinal)))
                Assert.True(!texts.TypedWords.Contains(int.Parse(word.Key.Split('.')[1], CultureInfo.InvariantCulture)) || word.Context.Any(x => x.StartsWith("ONLY TYPED", StringComparison.Ordinal)));
            Assert.All(texts.TypedWords, x => Assert.NotEmpty(texts.Answers[x]));

            // Christine is met before the texts of the ship
            // Kounos has a file of its own, with the people who are met there first
            Assert.Equal(["24_maini_beloveno", "24_maini_beloveno", "25_kounos_srimalinar", "25_kounos_srimalinar"],
                new[] { "map.260.", "talk.200.", "map.273.", "talk.230." }.Select(x => texts.Texts.First(y => y.IsUsed && y.Key.StartsWith(x, StringComparison.Ordinal)).Part));

            var toronto = texts.Texts.Where(x => x.Part == "20_toronto").ToList();
            Assert.InRange(toronto.FindIndex(x => x.Key.StartsWith("talk.183.", StringComparison.Ordinal)), 0, toronto.FindIndex(x => x.Key.StartsWith("map.300.", StringComparison.Ordinal)));
            Assert.Contains("Christine", toronto.Find(x => x.Key == "map.300.63")!.Context[1], StringComparison.Ordinal);

            var blocks = texts.Texts.GroupBy(x => x.Part).SelectMany(x => TranslationFile.Merge(x, [])).ToList();
            for (int i = 0; i < blocks.Count; i++)
                blocks[i].Translation = blocks[i].Original.TrimEnd() + $"ž{i}" + (char.IsWhiteSpace(blocks[i].Original[^1]) ? " " : ""); // Codes and all

            var checker = new Checker(new CheckerSettings(_ => true, x => x.Length, new Dictionary<string, string>()));
            Assert.Empty(blocks.SelectMany(checker.Check).Where(x => x.Severity == Severity.Error));

            Directory.CreateDirectory(folder);
            foreach (var file in Directory.GetFiles(Path.Combine(folder, "..", "Czech"), "*.json"))
                File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), true);
            ModWriter.Write(Path.Combine(folder, "Texts"), ModWriter.Build(blocks));

            HeadlessGame.Mods = ["Albion", "_TranslationTest"];
            var exchange = HeadlessGame.LoadAssets();
            exchange.Raise(new SetLanguageEvent("CZECH"), null);
            assets = exchange.Resolve<IAssetManager>();
            var wrong = new List<string>();
            foreach (var (key, expected) in blocks.SelectMany(x => x.Keys, (block, key) => (key, Game.Assets.OriginalTextFaults.Correct(key, block.Translation))))
            {
                var parts = key.Split('.');
                int Number(int i) => int.Parse(parts[i], CultureInfo.InvariantCulture);
                var text = parts[0] switch
                {
                    "system" => assets.LoadStringSafe((TextId)new AssetId(AssetType.Text, Number(1))),
                    "ui" => assets.LoadStringSafe((TextId)AssetId.From((Base.UAlbionString)Number(1))),
                    "item" => assets.LoadStringSafe((TextId)new AssetId(AssetType.ItemName, Number(1))),
                    "word" => assets.LoadStringSafe((TextId)new AssetId(AssetType.Word, Number(1))),
                    "name" => assets.LoadCharacterName(assets.LoadSheet(SheetId.Parse($"{parts[1]}.{parts[2]}"))),
                    "map" => assets.LoadStringSafe(new StringId(new StringSetId(AssetType.MapText, Number(1)), (ushort)Number(2))),
                    _ => assets.LoadStringSafe(new StringId(new StringSetId(AssetType.EventText, Number(1)), (ushort)Number(2)))
                };

                if (text != expected)
                    wrong.Add($"{key}: {text}");
            }

            // What a walk through all that is loaded finds in the language of the original
            const string left = "map.110.41";
            Assert.Empty(LoadedTexts.FindSame(original, LoadedTexts.Load(assets)).Except(["system.0"]));
            ModWriter.Write(Path.Combine(folder, "Texts"), ModWriter.Build(blocks.Where(x => !x.Keys.Contains(left))));
            exchange.Raise(new SetLanguageEvent("CZECH"), null);
            Assert.Contains(left, LoadedTexts.FindSame(original, LoadedTexts.Load(assets)));

            Assert.True(wrong.Count == 0, $"{wrong.Count}: {string.Join(Environment.NewLine, wrong.Take(20))}");
        }
        finally
        {
            HeadlessGame.Mods = ["Albion"];
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }

    /// <summary>Corrections of the English edition: the language stays, so there is less to look for, but codes and words count</summary>
    [Fact]
    public void CorrectionsTest()
    {
        var texts = new[]
        {
            Text("map.300.1", "The harbor is north.", "Harbor"), Text("map.300.2", "{LEAD}{NAME} sees \"it\"."), Text("map.300.3", "a {WORDtrophy}"),
            Text("word.600", "trophy"), Text("word.601", "price"), Text("word.602", "Trophy"), Text("word.603", "ladder")
        }.ToDictionary(x => x.Key, x => x);
        string[] lines =
        [
            "key\tclass\tEnglish\tGerman\tcorrected\twhy",
            "map.300.1\tdirection\tThe harbor is north.\tx\tThe harbor is south.\ta",
            "map.300.2\tletter\t{LEAD}{NAME} sees \"it\".\tx\tsees \"it\".\ta",
            "word.600\tkeyword\ttrophy\tx\tprize|price\ta",
            "word.602\tkeyword\tTrophy\tx\tprize\ta",
            "",
            "# left",
            "word.601\tleft"
        ];
        var blocks = Corrections.Parse(lines, texts);
        Assert.Equal(["map.300.1", "map.300.2", "word.600", "word.602"], blocks.SelectMany(x => x.Keys));
        Assert.Equal(["Harbor"], blocks[0].Context);
        Assert.Throws<FormatException>(() => Corrections.Parse(["", "map.300.1\tdirection"], texts));

        var checker = new Checker(new CheckerSettings(x => x < 128, x => x.Length * 5, new Dictionary<string, string> { ["harbor"] = "x" }, true));
        string Found(TranslationBlock block) => string.Join(' ', checker.Check(block).Select(x => $"{x.Severity} {x.Rule}"));
        Assert.Equal("", Found(blocks[0]));
        Assert.Equal("Error codes", Found(blocks[1]));
        blocks[1].Notes[0] = "codes: b";
        Assert.Equal("Note codes", Found(blocks[1]));

        // One person must not have two answers to one form. 600 and 602 are one word already
        var answers = new Dictionary<int, HashSet<string>> { [600] = ["A", "B"], [601] = ["B"], [602] = ["A"] };
        var problem = Assert.Single(Corrections.Check(blocks, texts, answers));
        Assert.Equal(("word.600", Severity.Error, true), (problem.Key, problem.Severity, problem.Message.Contains("and B can", StringComparison.Ordinal)));
        answers[601] = ["C"];
        Assert.Empty(Corrections.Check(blocks, texts, answers));
        texts["map.300.1"] = Text("map.300.1", "Another one");
        Assert.Equal("map.300.1", Assert.Single(Corrections.Check(blocks, texts, answers)).Key);

        var files = ModWriter.Build(blocks, true);
        Assert.Equal(["MapText/300.json", "word_corrections.json"], files.Keys);
        Assert.Equal("prize|price", files["word_corrections.json"]["600"]);

        // Of a text only the changed words are written, nothing else of the game
        var (number, changes) = files["MapText/300.json"].Select(x => (x.Key, (TextChanges)x.Value)).First();
        var block = blocks.Single(x => x.Keys[0] == $"map.300.{number}");
        Assert.Equal(block.Translation, changes.Apply(block.Original));
        Assert.DoesNotContain(block.Original, ModWriter.Serialize(files["MapText/300.json"]), StringComparison.Ordinal);
    }

    [Fact]
    public void PlainTextTest() => Assert.Equal("a b c", GameTexts.Plain("{INK 001}a^b {WORDx}{GEND c|d}"));
}
