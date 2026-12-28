using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Game.Events;
using UAlbion.Game.Text;

namespace UAlbion.Tools.Translation;

/// <summary>
/// Texts of the game for a translator, and back into a mod. Run it from the root of the repository, it needs the original game.
/// The files contain the texts of the game: they must never get into a repository or be published.
/// </summary>
static class Program
{
    const string Usage = """
        Translation inventory FOLDER            counts everything there is to translate
        Translation export FOLDER               writes one file per part of the game, keeps what is translated in them
        Translation plan FOLDER                 writes plan.tsv: people and maps in the order of the story, with sizes and the first keywords,
                                                and people.tsv: who has which portrait and which texts
        Translation check FOLDER [REPORT]       looks for mistakes
        Translation loaded REPORT MOD           from the root of a copy of the game: what is the same in the language of the mod, although it can be read
        Translation import FOLDER MODFOLDER     checks, then writes the folder Texts of the mod. Texts with errors are left out
        Translation corrections FILE MODFOLDER  the same with a list of corrections of the English edition, for mods/English
        """;

    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length < 2)
        {
            Console.WriteLine(Usage);
            return 2;
        }

        var folder = Path.GetFullPath(args[1]);
        if (IsInRepository(folder))
        {
            Console.WriteLine($"{folder} belongs to a repository. The texts of the game must not get there.");
            return 2;
        }

        AssetSystem.LoadEvents();
        if (args[0] == "corrections" && args.Length > 2 && IsInRepository(Path.GetFullPath(args[2])))
        {
            Console.WriteLine($"{args[2]} belongs to a repository. The texts of the game must not get there.");
            return 2;
        }

        if (args[0] == "loaded" && args.Length > 2)
            return Loaded(folder, args[2]);

        var exchange = AssetSystem.SetupSimple(new FileSystem(Directory.GetCurrentDirectory()), AssetMapping.Global, "Albion");
        var assets = exchange.Resolve<IAssetManager>();
        var texts = new GameTexts(assets);
        switch (args[0])
        {
            case "inventory": Inventory(texts, folder, assets); return 0;
            case "export": Export(texts, folder); return 0;
            case "plan": Plan(texts, folder); People(assets, folder); return 0;
            case "check": return Report(Check(Load(folder), texts, folder, assets), args.Length > 2 ? args[2] : null);
            case "import" when args.Length > 2:
            {
                var blocks = Load(folder);
                return Import(blocks, Check(blocks, texts, folder, assets), Path.Combine(folder, "report.txt"), args[2], false);
            }
            case "corrections" when args.Length > 2:
            {
                var known = texts.Texts.ToDictionary(x => x.Key, x => x);
                var blocks = Corrections.Parse(File.ReadLines(folder), known);
                var checker = new Checker(GetSettings(Path.GetDirectoryName(folder), assets) with { IsCorrection = true });
                return Import(blocks, blocks.SelectMany(checker.Check).Concat(Corrections.Check(blocks, known, texts.Answers)).ToList(), Path.ChangeExtension(folder, ".report.txt"), args[2], true);
            }
            default: Console.WriteLine(Usage); return 2;
        }
    }

    static int Import(List<TranslationBlock> blocks, List<Problem> problems, string report, string mod, bool areCorrections)
    {
        int result = Report(problems, report);
        var broken = problems.Where(x => x.Severity == Severity.Error).Select(x => x.Key).ToHashSet();
        var target = Path.Combine(Path.GetFullPath(mod), "Texts");
        if (!File.Exists(Path.Combine(mod, "modinfo.json")))
            throw new InvalidOperationException($"{mod} is no mod");

        var files = ModWriter.Build(blocks.Where(x => !broken.Contains(x.Keys[0])), areCorrections);
        ModWriter.Write(target, files);
        Console.WriteLine($"{files.Sum(x => x.Value.Count)} texts in {files.Count} files of {target}, {broken.Count} with errors left out");
        return result;
    }

    static int Loaded(string report, string mod)
    {
        var folder = Directory.GetCurrentDirectory(); // And not that of the program
        EventExchange Setup(params string[] mods) =>
            AssetSystem.Setup(folder, "Translation", AssetMapping.Global, new FileSystem(folder), new FormatJsonUtil(), mods);

        var exchange = Setup("Albion");
        exchange.Raise(new SetLanguageEvent(Base.Language.English), null);
        var assets = exchange.Resolve<IAssetManager>();
        var original = LoadedTexts.Load(assets);
        var parts = new GameTexts(assets).Texts.ToDictionary(x => x.Key, x => x.Part);

        exchange = Setup("Albion", mod);
        var language = exchange.Resolve<IModApplier>().AvailableLanguages.First(x => x.Id is not (Base.Language.English or Base.Language.German or Base.Language.French)).Id;
        exchange.Raise(new SetLanguageEvent(language), null);
        var translation = LoadedTexts.Load(exchange.Resolve<IAssetManager>());

        var same = LoadedTexts.FindSame(original, translation).ToList();
        File.WriteAllLines(report, same.Select(x => $"{parts.GetValueOrDefault(x, "nowhere")}\t{x}\t{original[x]}"));
        Console.WriteLine($"{original.Count} texts in {language}, the same as in English: {same.Count}");
        foreach (var group in same.GroupBy(x => parts.GetValueOrDefault(x, "nowhere")).OrderBy(x => x.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {group.Key}: {group.Count()}");
        return 0;
    }

    static bool IsInRepository(string folder)
    {
        for (var x = new DirectoryInfo(folder); x != null; x = x.Parent)
            if (Directory.Exists(Path.Combine(x.FullName, ".git")) || File.Exists(Path.Combine(x.FullName, ".git")))
                return true;
        return false;
    }

    static IEnumerable<string> Files(string folder) => Directory.Exists(folder) ? Directory.GetFiles(folder, "??_*.txt").Order(StringComparer.Ordinal) : [];
    static List<TranslationBlock> Load(string folder) => Files(folder).SelectMany(TranslationFile.Load).ToList();

    static void Export(GameTexts texts, string folder)
    {
        Directory.CreateDirectory(folder);
        var existing = Load(folder);
        foreach (var part in texts.Texts.GroupBy(x => x.Part).OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var blocks = TranslationFile.Merge(part, existing);
            TranslationFile.Save(Path.Combine(folder, part.Key + ".txt"),
            [
                part.Key,
                "EN is the original, CZ the translation, ? tells who says it and where, ! is for notes. One text is one line.",
                "Codes in {} and % stay as they are, also the words in {WORD...}: they are keys and nobody sees them. ^ is a new line.",
                "{GEND a|b|c} takes the form for a man, a woman or a thing. Forms of a keyword that can be typed too: Jirinaar|Jirinaaru.",
                "Contains texts of the game: never publish this file."
            ], blocks);
            Console.WriteLine($"{part.Key}: {blocks.Count} texts, {blocks.Count(x => x.Translation.Length > 0)} translated");
        }

        var known = texts.Texts.Select(x => x.Key).ToHashSet();
        foreach (var key in existing.SelectMany(x => x.Keys).Where(x => !known.Contains(x)))
            Console.WriteLine($"The game has no text {key}, it was removed");
    }

    static int CountWords(string text) => GameTexts.Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(x => x.Any(char.IsLetterOrDigit));

    static void Plan(GameTexts texts, string folder)
    {
        var translated = Load(folder).Where(x => x.Translation.Length > 0).SelectMany(x => x.Keys).ToHashSet();
        var seen = new HashSet<string>();
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var w = new StreamWriter(Path.Combine(folder, "plan.tsv"));
        w.WriteLine("file\tkeys\twho or where\ttexts\tnew texts\tnew words\ttranslated\tkeywords that come first here");
        foreach (var group in texts.Texts.Where(x => x.IsUsed).GroupBy(x => (x.Part, Keys: x.Key[..x.Key.LastIndexOf('.')])).OrderBy(x => x.Key.Part, StringComparer.Ordinal))
        {
            var fresh = group.Where(x => seen.Add(x.Original)).ToList();
            var keywords = group.Key.Keys.Split('.')[0] is "talk" or "map"
                ? group.SelectMany(x => Tokeniser.Tokenise(x.Original)).Where(x => x.Token == Token.Word).Select(x => ((string)x.Argument).Trim()).Where(words.Add).ToList()
                : [];
            w.WriteLine(string.Join('\t', group.Key.Part, group.Key.Keys, group.Key.Keys.Contains('.', StringComparison.Ordinal) ? group.First().Context[0] : "", group.Count(), fresh.Count,
                fresh.Sum(x => CountWords(x.Original)), group.Count(x => translated.Contains(x.Key)), string.Join(", ", keywords)));
        }
    }

    // The sheets call nearly everybody a man. The portrait tells more
    static void People(IAssetManager assets, string folder)
    {
        using var w = new StreamWriter(Path.Combine(folder, "people.tsv"));
        w.WriteLine("key\tname\trace\tgender in the data\tportrait\ttexts");
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.PartySheet).Concat(AssetMapping.Global.EnumerateAssetsOfType(AssetType.NpcSheet)))
            if (assets.LoadSheet(id) is { EventSetId.IsNone: false } sheet)
                w.WriteLine(string.Join('\t', $"name.{(id.Type == AssetType.PartySheet ? "PartySheet" : "NpcSheet")}.{id.Id}", sheet.GetName(Base.Language.English), sheet.Race, sheet.Gender, sheet.PortraitId.Id,
                    string.Join(' ', new[] { sheet.EventSetId, sheet.WordSetId }.Where(x => !x.IsNone).Select(x => $"talk.{x.Id}"))));
    }

    static CheckerSettings GetSettings(string folder, IAssetManager assets)
    {
        var fonts = new[] { Base.Font.Regular, Base.Font.Bold }.Select(x => assets.LoadFont(x, Base.Ink.White)).ToList();
        int Width(string text) => text.Select((c, i) => fonts[0].GetAdvance(c, i + 1 < text.Length ? text[i + 1] : ' ')).Sum();
        var path = Path.Combine(folder, "glossary.tsv");
        var glossary = !File.Exists(path) ? [] : File.ReadLines(path)
            .Select(x => x.Split('\t'))
            .Where(x => x.Length > 1 && x[0].Length > 0 && x[0][0] != '#' && x[1].Length > 0)
            .ToDictionary(x => x[0].Trim(), x => x[1].Trim());
        return new CheckerSettings(c => fonts.TrueForAll(x => x.SupportsCharacter(c)), Width, glossary);
    }

    static List<Problem> Check(List<TranslationBlock> blocks, GameTexts texts, string folder, IAssetManager assets)
    {
        var checker = new Checker(GetSettings(folder, assets));
        var problems = blocks.SelectMany(checker.Check).Concat(Checker.CheckWords(blocks, texts.Answers, texts.TypedWords)).Concat(Checker.CheckWhatIsRead(blocks, texts.Answers)).ToList();
        var known = texts.Texts.ToDictionary(x => x.Key, x => x);
        foreach (var block in blocks)
            foreach (var key in block.Keys)
                if (!known.TryGetValue(key, out var text))
                    problems.Add(new Problem(block.Keys[0], Severity.Error, "keys", $"the game has no text {key}"));
                else if (text.Original != block.Original)
                    problems.Add(new Problem(block.Keys[0], Severity.Error, "original", $"{key} is another text in the game, export it again"));

        var there = blocks.SelectMany(x => x.Keys).ToHashSet();
        foreach (var part in texts.Texts.Where(x => x.IsUsed && !there.Contains(x.Key)).GroupBy(x => x.Part))
            problems.Add(new Problem(part.First().Key, Severity.Warning, "missing", $"{part.Count()} texts of {part.Key} are in no file, export them"));
        return problems;
    }

    static int Report(List<Problem> problems, string path)
    {
        foreach (var x in problems.Where(x => x.Rule != "missing" && x.Severity != Severity.Note && !x.Message.EndsWith("only the English word is understood", StringComparison.Ordinal)).OrderBy(x => x.Severity).Take(60))
            Console.WriteLine(x);
        foreach (var x in problems.GroupBy(x => (x.Severity, x.Rule)).OrderBy(x => x.Key))
            Console.WriteLine($"{x.Key.Severity} {x.Key.Rule}: {x.Count()}");
        if (path != null)
            File.WriteAllLines(path, problems.OrderBy(x => x.Severity).ThenBy(x => x.Rule, StringComparer.Ordinal).Select(x => x.ToString()));
        return problems.Any(x => x.Severity == Severity.Error) ? 1 : 0;
    }

    static void Inventory(GameTexts texts, string folder, IAssetManager assets)
    {
        var width = GetSettings(folder, assets).Width;
        Directory.CreateDirectory(folder);
        using var w = new StreamWriter(Path.Combine(folder, "inventory.tsv"));
        void Line(params object[] cells)
        {
            var line = string.Join('\t', cells);
            w.WriteLine(line);
            Console.WriteLine(line);
        }

        Line("part", "kind", "texts", "different", "words", "words of different", "longest (letters)", "widest (points)", "markers of keywords", "other codes", "values");
        foreach (var group in texts.Texts.GroupBy(x => (x.Part, Kind: x.Key.Split('.')[0])).OrderBy(x => x.Key.Part, StringComparer.Ordinal).ThenBy(x => x.Key.Kind, StringComparer.Ordinal))
        {
            var different = group.Select(x => x.Original).Distinct().ToList();
            var codes = different.SelectMany(Tokeniser.Tokenise).ToList();
            Line(group.Key.Part, group.Key.Kind, group.Count(), different.Count, group.Sum(x => CountWords(x.Original)), different.Sum(CountWords),
                different.Max(x => GameTexts.Plain(x).Length), different.Max(x => width(GameTexts.Plain(x))),
                codes.Count(x => x.Token == Token.Word), codes.Count(x => x.Token is not (Token.Text or Token.Word or Token.Parameter or Token.NewLine)), codes.Count(x => x.Token == Token.Parameter));
        }

        var used = texts.Texts.Where(x => x.IsUsed).Select(x => x.Original).Distinct().ToList();
        Line("all that is used", "", texts.Texts.Count(x => x.IsUsed), used.Count, texts.Texts.Where(x => x.IsUsed).Sum(x => CountWords(x.Original)), used.Sum(CountWords));
        Line("not used", "", texts.Texts.Count(x => !x.IsUsed), "", texts.Texts.Where(x => !x.IsUsed).Sum(x => CountWords(x.Original)));
        Line("codes", "", string.Join(", ", used.SelectMany(Tokeniser.Tokenise).Where(x => x.Token is not (Token.Text or Token.Word)).GroupBy(x => x.Token).OrderByDescending(x => x.Count()).Select(x => $"{x.Key} {x.Count()}")));
    }
}
