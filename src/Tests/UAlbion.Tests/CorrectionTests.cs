using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Entities;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;
using UAlbion.Tools.Translation;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// Corrections of the English edition on top of its own texts. The frame of the English mod is filled with invented texts in a folder of its own.
/// </summary>
[Collection(GameDataCollection.Name)]
public sealed class CorrectionTests : IDisposable
{
    const string English = "ENGLISH";
    const string TestMod = "_CorrectionTest", TranslationMod = "_CorrectionTestLatin"; // Nothing with such a name gets into the repository
    readonly List<string> _log = [];

    static string Folder(string mod) => Path.Combine(GameDataFactAttribute.BasePath, "mods", mod);

    public void Dispose()
    {
        HeadlessGame.Mods = ["Albion"];
        HeadlessGame.Settings = null;
        foreach (var mod in new[] { TestMod, TranslationMod })
            if (GameDataFactAttribute.BasePath != null && Directory.Exists(Folder(mod)))
                Directory.Delete(Folder(mod), true);
    }

    static void Write(string file, object texts, string mod = TestMod)
    {
        var path = Path.Combine(Folder(mod), "Texts", file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(texts));
    }

    static void Copy(string frame, string mod, Func<string, string> change = null)
    {
        Directory.CreateDirectory(Folder(mod));
        foreach (var file in Directory.GetFiles(Folder(frame), "*.json"))
            File.WriteAllText(Path.Combine(Folder(mod), Path.GetFileName(file)), change == null ? File.ReadAllText(file) : change(File.ReadAllText(file)));
    }

    void BuildMods()
    {
        Dispose();
        Copy("English", TestMod);
        HeadlessGame.Mods = ["Albion", TestMod];
    }

    class LogWatcher : Component
    {
        public LogWatcher(List<string> log) => On<LogEvent>(e => log.Add(e.Message));
    }

    EventExchange Load(string language = English)
    {
        var exchange = HeadlessGame.LoadAssets();
        exchange.Attach(new LogWatcher(_log));
        exchange.Raise(new SetLanguageEvent(language), null);
        return exchange;
    }

    static WordId Word(int id) => new(AssetType.Word, id);
    static StringId Text(AssetType type, int set, int number) => new(new StringSetId(type, set), (ushort)number);
    static int[][] Meanings(IWordLookup words, int id) => words.GetMeanings(Word(id)).Select(x => x.Select(y => y.Id).ToArray()).ToArray();
    static List<ushort?> Numbers(IWordLookup words) => Enumerable.Range(0, 1500).Select(x => words.GetMergedIndex(Word(x))).ToList();

    [GameDataFact]
    public void OnlyWhatIsCorrectedChangesTest()
    {
        var published = Load().Resolve<IAssetManager>();
        var before = Enumerable.Range(0, 60).Select(x => published.LoadStringRaw(Text(AssetType.MapText, 300, x))).ToList();
        var item = published.LoadStringSafe(Base.ItemName.Sword);

        BuildMods();
        Write("system.json", new Dictionary<int, string> { [702] = "aa" });
        Write("items.json", new Dictionary<int, string> { [46] = "bb" }); // The set begins with the first thing
        Write("MapText/300.json", new Dictionary<int, string> { [5] = "cc" });
        Write("EventText/003.json", new Dictionary<int, string> { [0] = "dd" });
        Write("names.json", new Dictionary<string, string> { ["NpcSheet.17"] = "ee" });
        var assets = Load().Resolve<IAssetManager>();

        Assert.Equal("aa", assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame));
        Assert.Equal("bb", assets.LoadStringSafe(Base.ItemName.Pistol));
        Assert.Equal(item, assets.LoadStringSafe(Base.ItemName.Sword));
        Assert.Equal("dd", assets.LoadStringSafe(Text(AssetType.EventText, 3, 0)));
        Assert.Equal("ee", assets.LoadCharacterName(assets.LoadSheet(new SheetId(AssetType.NpcSheet, 17))));
        before[5] = "cc";
        Assert.Equal(before, Enumerable.Range(0, 60).Select(x => assets.LoadStringRaw(Text(AssetType.MapText, 300, x))));
        Assert.DoesNotContain(_log, x => x.Contains("[Language]", StringComparison.Ordinal)); // Nobody has to know that the rest isn't corrected
    }

    /// <summary>
    /// A correction without the text itself: it changes the text that it was made for. Whoever has another one, e.g. of another print of the game, keeps it, and one
    /// line in the log says so
    /// </summary>
    [GameDataFact]
    public void ChangedWordsOnlyTest()
    {
        var published = Load().Resolve<IAssetManager>();
        string[] before = [.. Enumerable.Range(0, 60).Select(x => published.LoadStringRaw(Text(AssetType.MapText, 300, x)))];
        var numbers = Enumerable.Range(0, 60).Where(x => before[x]?.Contains(' ', StringComparison.Ordinal) == true).Take(4).ToArray();
        string Corrected(int x) => before[x] + " aa";

        BuildMods();
        Write("MapText/300.json", numbers.ToDictionary(x => x, x => TextChanges.Between(x == numbers[1] || x == numbers[2] ? before[x] + "." : before[x], Corrected(x))));
        var assets = Load().Resolve<IAssetManager>();
        foreach (int x in Enumerable.Range(0, 60))
            Assert.Equal(x == numbers[0] || x == numbers[3] ? Corrected(x) : before[x], assets.LoadStringRaw(Text(AssetType.MapText, 300, x)));
        Assert.Contains($"2 texts are not corrected, as they are others than in the edition that was corrected: {TextPatch.DescribeNumbers([numbers[1], numbers[2]])}",
            Assert.Single(_log.Where(x => x.Contains("[Language]", StringComparison.Ordinal)).Distinct()), StringComparison.Ordinal);
    }

    /// <summary>The player sees the corrected word. The markers and the saved games know the published one, and it can still be typed</summary>
    [GameDataFact]
    public void CorrectedWordsTest()
    {
        var published = Load().Resolve<IWordLookup>();
        var numbers = Numbers(published);
        var (one, other) = (published.GetText(Word(718), English), published.GetText(Word(546), English));

        BuildMods();
        Write("word_corrections.json", new Dictionary<int, string> { [718] = "Caput|capita", [546] = "caedes", [1151] = "caedes", [1152] = "caedes", [600] = "caput" });
        var words = Load().Resolve<IWordLookup>();
        Assert.Equal("CAPUT", words.GetText(Word(718), English));
        Assert.Equal("Caput", words.GetShownText(Word(718)));
        Assert.Equal(published.GetShownText(Word(719)), words.GetShownText(Word(719)));
        Assert.Equal(numbers, Numbers(words));
        Assert.Equal(Word(718), words.ParseMarker(one));
        Assert.Equal(Word(546), words.ParseMarker(other));
        foreach (var typed in new[] { "Capita", one, one.ToLowerInvariant() })
            Assert.Equal(Word(718), words.Parse(typed));
        Assert.Equal(Word(546), words.Parse(other));
        Assert.Equal([[546, 1151, 1152]], Meanings(words, 1151)); // Still one word
        Assert.Equal([[718], [600]], Meanings(words, 718)); // One form for two: both answers, that of the chosen one first
        Assert.Equal([[600], [718]], Meanings(words, 600));
    }

    /// <summary>A translation that says nothing about names falls back to English, so it gets the corrected ones</summary>
    [GameDataFact]
    public void NamesOfATranslationWithoutAnyTest()
    {
        BuildMods();
        Copy("Czech", TranslationMod, x => x
            .Replace("\"Texts/names.json\": { \"Language\": \"CZECH\" }", "\"Texts/names.json\": { \"Language\": \"NOBODY\" }", StringComparison.Ordinal)
            .Replace("CZECH", "LATIN", StringComparison.Ordinal));
        Write("system.json", new Dictionary<int, string> { [702] = "aa" }, TranslationMod);
        Write("names.json", new Dictionary<string, string> { ["NpcSheet.17"] = "ee" });
        HeadlessGame.Mods = ["Albion", TestMod, TranslationMod];
        var assets = Load("LATIN").Resolve<IAssetManager>();
        Assert.Equal("aa", assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame));
        Assert.Equal("ee", assets.LoadCharacterName(assets.LoadSheet(new SheetId(AssetType.NpcSheet, 17))));
    }

    /// <summary>
    /// A damaged file costs its corrections and nothing else: the game starts, and the published texts are there. All other languages load the
    /// English ones too, at least for what they don't have.
    /// </summary>
    [GameDataTheory]
    [InlineData("system.json")]
    [InlineData("items.json")]
    [InlineData("MapText/300.json")]
    [InlineData("EventText/003.json")]
    [InlineData("word_corrections.json")]
    [InlineData("names.json")]
    public void DamagedFileTest(string file)
    {
        void Build(bool isPublished)
        {
            BuildMods();
            Copy("Czech", TranslationMod, x => x.Replace("CZECH", "LATIN", StringComparison.Ordinal));
            Write("system.json", new Dictionary<int, string> { [704] = "bb" }, TranslationMod);
            if (!isPublished)
            {
                Write("system.json", new Dictionary<int, string> { [702] = "aa" });
                Write("items.json", new Dictionary<int, string> { [46] = "cc" });
                Write("MapText/300.json", new Dictionary<int, string> { [5] = "dd" });
                Write("EventText/003.json", new Dictionary<int, string> { [0] = "ee" });
                Write("word_corrections.json", new Dictionary<int, string> { [718] = "ff" });
                Write("names.json", new Dictionary<string, string> { ["NpcSheet.17"] = "gg" });
            }

            HeadlessGame.Mods = ["Albion", TestMod, TranslationMod];
        }

        Dictionary<string, string> All(string language)
        {
            HeadlessGame.Settings = new TestSettings { Text = $$"""{ "User.Gameplay.Language": "{{language}}", "ConfigVersion": 1 }""" }; // From the start on
            var exchange = HeadlessGame.LoadAssets();
            exchange.Attach(new LogWatcher(_log));
            var assets = exchange.Resolve<IAssetManager>();
            Assert.Equal(language, V.User.Gameplay.Language.Read(exchange.Resolve<ISettings>()));
            var result = new Dictionary<string, string>
            {
                ["system.json"] = assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame),
                ["items.json"] = assets.LoadStringSafe(Base.ItemName.Pistol),
                ["EventText/003.json"] = assets.LoadStringSafe(Text(AssetType.EventText, 3, 0)),
                ["word_corrections.json"] = exchange.Resolve<IWordLookup>().GetShownText(Word(718)),
                ["names.json"] = assets.LoadCharacterName(assets.LoadSheet(new SheetId(AssetType.NpcSheet, 17))),
                ["MapText/300.json"] = string.Join('\n', Enumerable.Range(0, 60).Select(x => assets.LoadStringSafe(Text(AssetType.MapText, 300, x))))
            };
            Assert.DoesNotContain(result.Values, x => x.Contains("MISSING STRING", StringComparison.Ordinal));
            return result;
        }

        Build(true);
        var languages = Load().Resolve<IModApplier>().AvailableLanguages.Select(x => x.Id).ToList();
        Assert.Superset(new HashSet<string> { English, "LATIN" }, languages.ToHashSet());
        var published = languages.ToDictionary(x => x, All);
        Build(false);
        var corrected = languages.ToDictionary(x => x, All);
        Assert.NotEqual(published[English][file], corrected[English][file]);

        var path = Path.Combine(Folder(TestMod), "Texts", file);
        var good = File.ReadAllText(path);
        foreach (var damaged in new[] { good[..^3], "null", "[ 1 ]", "" })
        {
            File.WriteAllText(path, damaged);
            foreach (var language in languages)
            {
                _log.Clear();
                var found = All(language);
                Assert.Equal(published[language][file], found[file]);
                foreach (var other in corrected[language].Keys.Where(x => x != file))
                    Assert.Equal(corrected[language][other], found[other]);
                if (language == English && damaged.Length > 0 && (damaged, file) != ("null", "word_corrections.json")) // That says there are none
                    Assert.Contains(_log, x => x.Contains("can't be read", StringComparison.Ordinal) && x.Contains(Path.GetDirectoryName(file) is { Length: > 0 } ? $"{int.Parse(Path.GetFileNameWithoutExtension(file))}" : file, StringComparison.Ordinal));
            }
        }
    }

    /// <summary>The list belongs to the language that is shown now, whatever was shown before in the same game</summary>
    [GameDataFact]
    public void CorrectedWordsGoWithTheirLanguageTest()
    {
        BuildMods();
        Copy("Czech", TranslationMod, x => x.Replace("CZECH", "LATIN", StringComparison.Ordinal));
        Write("system.json", new Dictionary<int, string> { [702] = "aa" }, TranslationMod);
        Write("words2.json", new Dictionary<int, string> { [718] = "Dux" }, TranslationMod);
        Write("word_corrections.json", new Dictionary<int, string> { [718] = "Caput" });
        HeadlessGame.Mods = ["Albion", TestMod, TranslationMod];
        var exchange = Load();
        var words = exchange.Resolve<IWordLookup>();
        foreach (var (language, shown) in new[] { (English, "Caput"), ("LATIN", "Dux"), (English, "Caput") })
        {
            exchange.Raise(new SetLanguageEvent(language), null);
            Assert.Equal(shown, words.GetShownText(Word(718)));
            Assert.Equal(shown == "Caput" ? Word(718) : WordId.None, words.Parse("caput"));
        }
    }

    /// <summary>A list that is scrolled is as wide as its longest word, as it is shown and not as it was published</summary>
    [GameDataFact]
    public void WidthOfTheListTest()
    {
        const string longest = "Caput mundi et omnium rerum quae sunt et erunt";
        float Width()
        {
            var game = new HeadlessGame();
            game.Exchange.Raise(new SetLanguageEvent(English), null);
            var window = new ConversationTopicWindow(1);
            game.Exchange.Attach(window);
            _ = window.GetWords(Enumerable.Range(700, 30).ToDictionary(Word, x => x == 718 ? WordStatus.Discussed : WordStatus.Mentioned)); // Far down in the list
            float result = window.GetSize().X;
            Assert.True(!HeadlessGame.Mods.Contains(TestMod) || result >= game.Exchange.Resolve<ITextManager>().Measure(new TextBlock(longest)).X);
            Assert.DoesNotContain(ConversationPlayer.Descendants(window).OfType<UiTextBlock>(), x => x.Block.Text == longest); // It can't be seen yet
            window.Remove();
            return result;
        }

        var published = Width();
        BuildMods();
        Write("word_corrections.json", new Dictionary<int, string> { [718] = longest });
        Assert.True(Width() > published + 40);
    }

    /// <summary>What the editor loads, without the cache of the game</summary>
    [EditionTheory]
    [InlineData("GERMAN")]
    [InlineData("FRENCH")]
    public void NamesWithoutTheCacheTest(string language)
    {
        BuildMods();
        Write("names.json", new Dictionary<string, string> { ["NpcSheet.17"] = "ee" });
        var exchange = Load();
        var raw = new Game.Assets.RawAssetManager();
        exchange.Attach(raw);
        var id = new SheetId(AssetType.NpcSheet, 17);
        Assert.Equal("ee", raw.LoadCharacterName(raw.LoadSheet(id)));
        exchange.Raise(new SetLanguageEvent(language), null);
        Assert.Equal(raw.LoadSheet(id).GetName(language), raw.LoadCharacterName(raw.LoadSheet(id)));
    }

    /// <summary>What the player finds in the list of words</summary>
    [GameDataFact]
    public void CorrectedWordIsInTheListTest()
    {
        BuildMods();
        Write("word_corrections.json", new Dictionary<int, string> { [718] = "Caput|capita" });
        var game = new HeadlessGame();
        game.Exchange.Raise(new SetLanguageEvent(English), null);
        var window = new ConversationTopicWindow(1);
        game.Exchange.Attach(window);
        _ = window.GetWords(new Dictionary<WordId, WordStatus> { [Word(718)] = WordStatus.Mentioned, [Word(719)] = WordStatus.Discussed });
        window.GetSize();
        var shown = ConversationPlayer.Descendants(window).OfType<UiTextBlock>().Select(x => x.Block.Text).ToList();
        Assert.Contains(shown, x => x.Contains("Caput", StringComparison.Ordinal));
        Assert.Contains(shown, x => x.Contains(game.Assets.LoadStringSafe(Word(719)), StringComparison.Ordinal));
        Assert.DoesNotContain(shown, x => x.Contains(game.Assets.LoadStringSafe(Word(718)), StringComparison.Ordinal));
        window.Remove();
    }

    /// <summary>A translation has the markers of the published edition. What it doesn't have comes from the corrected one</summary>
    [GameDataFact]
    public void TranslationsAreLeftAloneTest()
    {
        const string latin = "LATIN";
        BuildMods();
        Copy("Czech", TranslationMod, x => x.Replace("CZECH", latin, StringComparison.Ordinal));
        Write("system.json", new Dictionary<int, string> { [702] = "aa", [704] = "bb" }, TranslationMod);
        Write("words2.json", new Dictionary<int, string> { [718] = "dux" }, TranslationMod);
        string[] mods = ["Albion", TranslationMod];

        HeadlessGame.Mods = mods;
        var before = Load(latin);
        var words = before.Resolve<IWordLookup>();
        var assets = before.Resolve<IAssetManager>();
        var numbers = Numbers(words);
        var name = assets.LoadCharacterName(assets.LoadSheet(new SheetId(AssetType.NpcSheet, 17)));
        var marker = assets.LoadStringRaw(Word(718), English);
        var meanings = Enumerable.Range(500, 700).Select(x => string.Join(' ', Meanings(words, x).SelectMany(y => y))).ToList();

        Write("system.json", new Dictionary<int, string> { [702] = "cc", [705] = "dd" });
        Write("word_corrections.json", new Dictionary<int, string> { [718] = "caput", [600] = "caput" });
        foreach (var order in new string[][] { [.. mods, TestMod], ["Albion", TestMod, TranslationMod] })
        {
            _log.Clear();
            HeadlessGame.Mods = order;
            var after = Load(latin);
            words = after.Resolve<IWordLookup>();
            assets = after.Resolve<IAssetManager>();
            Assert.Equal("aa", assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame));
            Assert.Equal("bb", assets.LoadStringSafe(Base.SystemText.MainMenu_LoadGame));
            Assert.Equal("dd", assets.LoadStringSafe(Base.SystemText.MainMenu_SaveGame));
            Assert.Equal("DUX", words.GetText(Word(718), latin));
            Assert.Equal(Word(718), words.ParseMarker(marker));
            Assert.Equal(numbers, Numbers(words));
            Assert.Equal(meanings, Enumerable.Range(500, 700).Select(x => string.Join(' ', Meanings(words, x).SelectMany(y => y))));
            Assert.Equal(WordId.None, words.Parse("caput"));
            Assert.Equal(name, assets.LoadCharacterName(assets.LoadSheet(new SheetId(AssetType.NpcSheet, 17))));
            Assert.Single(_log, x => x.Contains("[Language]", StringComparison.Ordinal) && x.Contains("SystemStrings", StringComparison.Ordinal)); // What the translation hasn't got, once
        }
    }

    /// <summary>
    /// There was a choice to play with the known faults of the original. Whoever had it on gets the repaired game as well. For comparisons with
    /// the original there is a variable that lasts as long as the program runs.
    /// </summary>
    [GameDataFact]
    public void OriginalFaultsAreNoSettingTest()
    {
        const string former = "User.Gameplay.OriginalFaults", variable = "User.Debug.OriginalFaults";
        var settings = HeadlessGame.Settings = new TestSettings { Text = $"{{ \"ConfigVersion\": 1, \"{former}\": true, \"{variable}\": true, \"User.Audio.MusicVolume\": 33 }}" };
        var exchange = Load();
        bool HasFaults() => V.User.Debug.OriginalFaults.Read(exchange.Resolve<ISettings>());
        Assert.False(HasFaults());
        Assert.Equal(33, V.User.Audio.MusicVolume.Read(exchange.Resolve<ISettings>()));
        Assert.DoesNotContain(_log, x => x.Contains("OriginalFaults", StringComparison.Ordinal));
        Assert.Contains("\"User.Audio.MusicVolume\"", settings.Text, StringComparison.Ordinal);

        exchange.Raise(new SetVarEvent(variable, "true"), null);
        Assert.True(HasFaults());
        exchange.Raise(new SetMusicVolumeEvent(77), null);
        exchange.Raise(new SaveSettingsEvent(), null);
        Assert.Contains("77", settings.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("OriginalFaults", settings.Text, StringComparison.Ordinal);
        ((Game.Settings.SettingsManager)exchange.Resolve<ISettings>()).Reload(); // As after a change of the configuration
        Assert.True(HasFaults());

        exchange.Raise(new ResetVarEvent(variable), null);
        Assert.False(HasFaults());
        exchange = Load();
        Assert.False(HasFaults());
    }

    /// <summary>
    /// Every text of the other languages, before and after, with the real corrections if they are there (each text of the English edition corrected
    /// otherwise). Only what a language doesn't have can change, because that comes in English.
    /// </summary>
    [GameDataFact]
    public void EveryTextOfTheOtherLanguagesStaysTest()
    {
        static bool Has(string mod) => File.Exists(Path.Combine(Folder(mod), "Texts", "system.json"));
        string[] mods = Has("Czech") ? ["Albion", "Czech"] : ["Albion"];
        HeadlessGame.Mods = mods;
        var languages = Load().Resolve<IModApplier>().AvailableLanguages.Select(x => x.Id).ToList();
        Dictionary<string, string> All(string language)
        {
            var exchange = Load(language);
            var result = LoadedTexts.Load(exchange.Resolve<IAssetManager>());
            for (int i = 500; i < 1300; i++)
                result[$"shown.{i}"] = exchange.Resolve<IWordLookup>().GetShownText(Word(i));
            return result;
        }

        var before = languages.ToDictionary(x => x, All);
        var english = before[English];
        var corrections = "English";
        if (!Has(corrections))
        {
            corrections = TestMod;
            Copy("English", TestMod);
            var numbers = english.Keys.Select(x => x.Split('.')).ToList();
            Write("system.json", numbers.Where(x => x[0] == "system").ToDictionary(x => x[1], _ => "aa"));
            foreach (var (kind, folder) in new[] { ("talk", "EventText"), ("map", "MapText") })
                foreach (var set in numbers.Where(x => x[0] == kind).GroupBy(x => x[1]))
                    Write($"{folder}/{int.Parse(set.Key):D3}.json", set.ToDictionary(x => x[2], _ => "aa"));
            Write("word_corrections.json", Enumerable.Range(500, 800).ToDictionary(x => x, x => $"a{x}"));
        }

        HeadlessGame.Mods = [.. mods, corrections];
        var after = languages.ToDictionary(x => x, All);
        Assert.True(english.Count(x => after[English][x.Key] != x.Value) > 400);
        foreach (var language in languages.Where(x => x != English))
        {
            var changed = before[language].Where(x => after[language][x.Key] != x.Value).Select(x => x.Key).ToList();
            Assert.All(changed, x => Assert.Equal(english[x], before[language][x]));
            Assert.InRange(changed.Count, 0, before[language].Count / 20);
        }
    }

    /// <summary>The German and the French edition have names and words of their own</summary>
    [EditionTheory]
    [InlineData("GERMAN")]
    [InlineData("FRENCH")]
    public void OtherEditionsAreLeftAloneTest(string language)
    {
        List<string> All()
        {
            var exchange = Load(language);
            var (assets, words) = (exchange.Resolve<IAssetManager>(), exchange.Resolve<IWordLookup>());
            var person = assets.LoadSheet(new SheetId(AssetType.NpcSheet, 17));
            return
            [
                assets.LoadCharacterName(person), words.GetText(Word(718), language), assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame),
                assets.LoadStringSafe(Base.ItemName.Pistol), assets.LoadStringSafe(Text(AssetType.MapText, 300, 5)), words.Parse("caput").ToString(),
                .. Numbers(words).Select(x => $"{x}")
            ];
        }

        var before = All();
        BuildMods();
        Write("system.json", new Dictionary<int, string> { [702] = "aa" });
        Write("items.json", new Dictionary<int, string> { [46] = "bb" });
        Write("MapText/300.json", new Dictionary<int, string> { [5] = "cc" });
        Write("names.json", new Dictionary<string, string> { ["NpcSheet.17"] = "ee" });
        Write("word_corrections.json", new Dictionary<int, string> { [718] = "caput" });
        Assert.Equal(before, All());
    }
}
