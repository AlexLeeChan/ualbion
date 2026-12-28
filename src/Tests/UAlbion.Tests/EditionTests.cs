using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Assets;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>A test with the texts of the German and the French edition, which most owners of the game don't have</summary>
public sealed class EditionTheoryAttribute : TheoryAttribute
{
    static bool Has(string language) => File.Exists(Path.Combine(GameDataFactAttribute.BasePath, "ALBION", "CD", "XLDLIBS", language, "SYSTEXTS"));
    public EditionTheoryAttribute() =>
        Skip = GameDataFactAttribute.Reason ?? (Has("GERMAN") && Has("FRENCH") ? null : "The German and the French texts are not available");
}

/// <summary>The languages of the original game beside the English one, first with invented texts, then with those of the installed game</summary>
[Collection(GameDataCollection.Name)]
public sealed class EditionTests : IDisposable
{
    const string Language = "LATIN";
    const string TestMod = "_EditionTest";
    readonly string _folder = GameDataFactAttribute.BasePath == null ? null : Path.Combine(GameDataFactAttribute.BasePath, "mods", TestMod);
    readonly List<string> _log = [];

    public void Dispose()
    {
        HeadlessGame.Mods = ["Albion"];
        HeadlessGame.IsHidden = null;
        HeadlessGame.Settings = null;
        if (_folder != null && Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    void Write(string file, object texts)
    {
        var path = Path.Combine(_folder, "Texts", file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(texts));
    }

    /// <summary>The frame of the Czech mod as an edition of its own: whole sets of texts, nothing is put on top of the English ones</summary>
    void BuildMod(bool isOriginal = true)
    {
        Dispose();
        Directory.CreateDirectory(_folder);
        foreach (var file in Directory.GetFiles(Path.Combine(_folder, "..", "Czech"), "*.json"))
        {
            File.WriteAllText(Path.Combine(_folder, Path.GetFileName(file)), File.ReadAllText(file)
                .Replace("CZECH", Language, StringComparison.Ordinal)
                .Replace("textPatch", "json", StringComparison.Ordinal)
                .Replace("\"Fallback\":", isOriginal ? "\"IsOriginal\": true, \"Fallback\":" : "\"Fallback\":", StringComparison.Ordinal));
        }

        HeadlessGame.Mods = ["Albion", TestMod];
    }

    class LogWatcher : Component
    {
        public LogWatcher(List<string> log) => On<LogEvent>(e => log.Add(e.Message));
    }

    EventExchange Load(string language)
    {
        var exchange = HeadlessGame.LoadAssets();
        exchange.Attach(new LogWatcher(_log));
        exchange.Raise(new SetLanguageEvent(language), null);
        return exchange;
    }

    static WordId Word(int id) => new(AssetType.Word, id);
    static int[][] Meanings(IWordLookup words, int id) => words.GetMeanings(Word(id)).Select(x => x.Select(y => y.Id).ToArray()).ToArray();
    static IEnumerable<string> Offered(EventExchange exchange) => exchange.Resolve<IModApplier>().AvailableLanguages.Select(x => x.Id);
    static List<int> AllWords(IAssetManager assets) => Enumerable.Range(0, 1500).Where(x => !string.IsNullOrWhiteSpace(assets.LoadStringRaw(Word(x)))).ToList();

    /// <summary>The spelling of the edition decides what is one word, but saved games count those of the English one</summary>
    [GameDataFact]
    public void WordsOfAnotherEditionTest()
    {
        var english = Load("ENGLISH").Resolve<IWordLookup>();
        Assert.Equal([[546, 1151, 1152]], Meanings(english, 1152)); // One word there
        Assert.NotEqual(english.GetMergedIndex(Word(582)), english.GetMergedIndex(Word(583)));
        var numbers = Enumerable.Range(0, 1500).Select(x => english.GetMergedIndex(Word(x))).ToList();

        BuildMod();
        Write("system.json", new Dictionary<int, string> { [702] = "aa" }); // Otherwise nobody can choose it
        Write("words2.json", new Dictionary<int, string> { [546] = "caedes", [582] = "granum", [583] = "granum", [527] = "Käsegröße", [600] = "domus Dei", [601] = "Käpt+n" });
        Write("words3.json", new Dictionary<int, string> { [1151] = "insidiae", [1152] = "Caedes" });
        var words = Load(Language).Resolve<IWordLookup>();

        Assert.Equal([[546, 1152]], Meanings(words, 1152));
        Assert.Equal([[1151]], Meanings(words, 1151));
        Assert.Equal([[582], [583]], Meanings(words, 582)); // One word here, two answers
        Assert.Equal([[583], [582]], Meanings(words, 583));
        Assert.Equal(numbers, Enumerable.Range(0, 1500).Select(x => words.GetMergedIndex(Word(x))));

        Assert.Equal(Word(546), words.ParseMarker("caedes"));
        Assert.Equal(Word(1151), words.ParseMarker("Insidiae"));
        Assert.Equal(Word(600), words.ParseMarker("dom us Dei")); // A slip of the French edition
        Assert.Equal(Word(546), words.ParseMarker("murder")); // The text is not there and comes in English
        Assert.Equal(WordId.None, words.ParseMarker("domusque"));
        Assert.Equal(WordId.None, words.ParseMarker(" "));
        foreach (var typed in new[] { "käsegröße", "KASEGROSSE", "Kaesegroesse", "käsegrösse", "kasegroße" })
            Assert.Equal(Word(527), words.Parse(typed));
        foreach (var typed in new[] { "Käpt+n", "käpt'n", "Kaept'n", "KAPT'N" })
            Assert.Equal(Word(601), words.Parse(typed));
        Assert.Equal(Word(546), words.Parse("Murder"));
        Assert.Equal(WordId.None, words.Parse("dom us"));
    }

    [GameDataFact]
    public void SingleTextsThatAreMissingComeInEnglishTest()
    {
        var english = Load("ENGLISH").Resolve<IAssetManager>();
        var map = (StringSetId)new AssetId(AssetType.MapText, 300);
        var plain = english.LoadStringSet(map, null);
        var (load, newGame) = (english.LoadStringSafe(Base.SystemText.MainMenu_LoadGame), english.LoadStringSafe(Base.SystemText.MainMenu_NewGame));

        BuildMod();
        Assert.DoesNotContain(Language, Offered(Load("ENGLISH")));
        Write("system.json", new Dictionary<int, string> { [702] = "aa", [704] = " " });
        Write("MapText/300.json", new Dictionary<int, string> { [2] = "bb", [plain.Count] = "cc" });
        var exchange = Load(Language);
        var assets = exchange.Resolve<IAssetManager>();
        Assert.Contains(Language, Offered(exchange));
        Assert.Equal("aa", assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame));
        Assert.Equal(load, assets.LoadStringSafe(Base.SystemText.MainMenu_LoadGame));
        var set = assets.LoadStringSet(map, null);
        Assert.Equal(plain.Count + 1, set.Count);
        for (int i = 0; i <= plain.Count; i++)
            Assert.Equal(i == 2 ? "bb" : i == plain.Count ? "cc" : plain.GetString(new StringId(map, (ushort)i)), set.GetString(new StringId(map, (ushort)i)));
        Assert.Contains(_log, x => x.Contains("MapText", StringComparison.Ordinal) && x.Contains($"not there in {Language}: 1, 3-", StringComparison.Ordinal));
        exchange.Raise(new SetLanguageEvent("ENGLISH"), null);
        Assert.Equal(newGame, assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame));

        // Whoever copies a language wants to have what is really there
        var disk = new FileSystem(GameDataFactAttribute.BasePath);
        using var converter = new AssetConverter("ualbion-tests", AssetMapping.Global, disk, new FormatJsonUtil(), ["Albion", TestMod], "Unpacked");
        Assert.Contains(Language, converter.DiscoverLanguages(Base.SystemText.MainMenu_NewGame));
        var from = (ModApplier)typeof(AssetConverter).GetField("_from", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(converter);
        Assert.Equal(2, ((IStringSet)from!.LoadAsset(AssetId.From(Base.Special.SystemStrings), Language)).Count);
        Assert.Null(from.LoadAsset(new AssetId(AssetType.MapText, 110), Language));
    }

    /// <summary>What this program adds to a language of the original is not the language</summary>
    [GameDataFact]
    public void AdditionsAloneAreNoLanguageTest()
    {
        BuildMod();
        var path = Path.Combine(_folder, "assets.json");
        var config = File.ReadAllText(path);
        var file = "\"Texts/system.json\": {";
        Assert.Contains(file, config, StringComparison.Ordinal);
        File.WriteAllText(path, config.Replace(file, $"\"Texts/additions.json\": {{ \"Language\": \"{Language}\", \"Loader\": \"textPatch\" }}, {file}", StringComparison.Ordinal));
        Write("additions.json", new Dictionary<int, string> { [704] = "bb" });
        Assert.DoesNotContain(Language, Offered(Load("ENGLISH")));
        Write("system.json", new Dictionary<int, string> { [702] = "aa" });
        var exchange = Load(Language);
        Assert.Contains(Language, Offered(exchange));
        var assets = exchange.Resolve<IAssetManager>();
        Assert.Equal(("aa", "bb"), (assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame), assets.LoadStringSafe(Base.SystemText.MainMenu_LoadGame)));
        Assert.DoesNotContain(_log, x => x.Contains("not translated", StringComparison.Ordinal));
    }

    /// <summary>What the player sees: the menu, words, things, people, texts of this program, and the language that the options show</summary>
    static List<string> Everything(EventExchange exchange)
    {
        var assets = exchange.Resolve<IAssetManager>();
        return
        [
            assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame), assets.LoadStringSafe(Base.UAlbionString.LanguageLabel), assets.LoadStringSafe(Base.ItemName.Sword),
            assets.LoadStringSafe(Word(700)), assets.LoadCharacterName(assets.LoadSheet(Base.MonsterSheet.Beastmaster)),
            assets.LoadStringSafe(new StringId(new StringSetId(AssetType.MapText, 300), 2)), assets.LoadStringSafe(new StringId(new StringSetId(AssetType.EventText, 183), 1)),
            string.Join(' ', exchange.Resolve<IWordLookup>().GetMeanings(Word(700)).SelectMany(x => x)),
            UAlbion.Game.V.User.Gameplay.Language.Read(exchange.Resolve<Api.Settings.ISettings>())
        ];
    }

    /// <summary>Each language can be put in and taken out on its own. Whoever has chosen one that is gone has all of the game in English, not a mixture</summary>
    [GameDataFact]
    public void EveryCombinationOfLanguagesTest()
    {
        var english = Everything(Load("ENGLISH"));
        bool hasFiles = new EditionTheoryAttribute().Skip == null;
        for (int i = 0; i < 8; i++)
        {
            if (!hasFiles && i % 4 != 0)
                continue;

            string[] languages = [.. new[] { "GERMAN", "FRENCH" }.Where((_, n) => (i >> n & 1) != 0)];
            bool hasTranslation = i >= 4;
            Dispose();
            if (hasTranslation)
            {
                BuildMod();
                Write("system.json", new Dictionary<int, string> { [702] = "aa" });
            }

            HeadlessGame.IsHidden = path => new[] { "GERMAN", "FRENCH" }.Except(languages).Any(x => path.Replace('\\', '/').Contains($"/CD/XLDLIBS/{x}/", StringComparison.OrdinalIgnoreCase) || path.Replace('\\', '/').Contains($"/CD/VIDEO/{x}/", StringComparison.OrdinalIgnoreCase));
            string[] all = ["ENGLISH", .. languages, .. hasTranslation ? new[] { Language } : []];
            Assert.Equal(all.Order(), Offered(Load("ENGLISH")).Order());
            Assert.Equal(english, Everything(Load("ENGLISH")));
            foreach (var language in new[] { "GERMAN", "FRENCH", Language, "KLINGON" })
            {
                // By a key or a command
                var chosen = Everything(Load(language));
                if (all.Contains(language))
                {
                    Assert.Equal(language, chosen[^1]);
                    Assert.NotEqual(english[0], chosen[0]);
                }
                else Assert.Equal(english, chosen);

                // It is in the settings from the last time
                HeadlessGame.Settings = new TestSettings { Text = SettingsWith(language) };
                Assert.Equal(chosen, Everything(HeadlessGame.LoadAssets()));
                HeadlessGame.Settings = null;
            }
        }
    }

    static string SettingsWith(string language) => $$"""{ "User.Gameplay.Language": "{{language}}", "ConfigVersion": 1 }""";
    static string LanguageIn(string settings) => JsonDocument.Parse(settings).RootElement.TryGetProperty("User.Gameplay.Language", out var x) ? x.GetString() : null;

    /// <summary>One start without the texts of the language must not cost the player his choice, whatever else he changes in the settings then</summary>
    [GameDataTheory]
    [InlineData(Language)] // A mod that isn't loaded this time
    [InlineData("GERMAN")]
    [InlineData("FRENCH")]
    public void ChoiceStaysInTheSettingsTest(string language)
    {
        bool isMod = language == Language;
        if (isMod)
        {
            BuildMod();
            Write("system.json", new Dictionary<int, string> { [702] = "aa" });
        }
        else if (new EditionTheoryAttribute().Skip != null)
            return;

        void Take(bool away)
        {
            HeadlessGame.Mods = isMod && !away ? ["Albion", TestMod] : ["Albion"];
            HeadlessGame.IsHidden = !isMod && away ? path => path.Replace('\\', '/').Contains($"/CD/XLDLIBS/{language}/", StringComparison.OrdinalIgnoreCase) : null;
        }

        var settings = HeadlessGame.Settings = new TestSettings { Text = SettingsWith(language) };
        Take(true);
        var english = Everything(HeadlessGame.LoadAssets());
        Assert.Equal("ENGLISH", english[^1]);
        var exchange = HeadlessGame.LoadAssets();
        exchange.Raise(new SetMusicVolumeEvent(77), null);
        exchange.Raise(new SaveSettingsEvent(), null);
        Assert.Contains("77", settings.Text, StringComparison.Ordinal);
        Assert.Equal(language, LanguageIn(settings.Text));

        Take(false);
        exchange = HeadlessGame.LoadAssets();
        var own = Everything(exchange);
        Assert.Equal(language, own[^1]);
        Assert.NotEqual(english[0], own[0]);

        // Whoever chooses anew in the meantime has chosen, also if it is English
        Take(true);
        exchange = HeadlessGame.LoadAssets();
        exchange.Raise(new SetLanguageEvent(language), null); // By a key: this one can't be had now, and nothing changes
        exchange.Raise(new SaveSettingsEvent(), null);
        Assert.Equal(language, LanguageIn(settings.Text));
        exchange.Raise(new SetLanguageEvent("ENGLISH"), null);
        exchange.Raise(new SaveSettingsEvent(), null);
        Assert.Equal("ENGLISH", LanguageIn(settings.Text));
        Take(false);
        Assert.Equal(english[0], Everything(HeadlessGame.LoadAssets())[0]);
    }

    /// <summary>"Captain" has two numbers. German and French texts begin with the other one, and a game that knows it can go on in English</summary>
    [GameDataTheory]
    [InlineData(694)]
    [InlineData(695)]
    [InlineData(694, 695)]
    public void WordsOfAGameInAnotherLanguageTest(params int[] known)
    {
        var game = Start("ENGLISH");
        foreach (var number in known)
            game.State.DiscoverWord(Word(number));

        var player = new ConversationPlayer(BlockId.QueryWord, game.Assets.LoadStringSafe(Word(694)), times: 3);
        game.Exchange.Attach(player);
        var task = game.Exchange.RaiseA(new StartDialogueEvent(Base.NpcSheet.JoeBernard2), null);
        var colours = new List<InkId>();
        player.Play(game, () =>
        {
            foreach (var window in ConversationPlayer.Descendants((Component)game.Exchange.Resolve<IDialogManager>()).OfType<Game.Gui.Dialogs.ConversationTopicWindow>())
            {
                foreach (var text in ConversationPlayer.Descendants(window).OfType<UiText>().ToList())
                    text.GetSize();
                colours.AddRange(ConversationPlayer.Descendants(window).OfType<UiTextBlock>().Where(x => x.Block.Text == game.Assets.LoadStringSafe(Word(694))).Select(x => x.Block.InkId));
            }

            return task.IsCompleted;
        });
        player.Remove();
        var changes = colours.Select(x => (Base.Ink)x.Id).Where((x, i) => i == 0 || x != (Base.Ink)colours[i - 1].Id);
        Assert.Equal([Base.Ink.Yellow, Base.Ink.White], changes); // White from the first answer on
    }

    /// <summary>What everybody can read, in lines of a certain width</summary>
    static List<string> Lines(HeadlessGame game, string text, int width)
    {
        var element = new UiText(game.Exchange.Resolve<ITextFormatter>().Format(text), width);
        game.Exchange.Attach(element);
        element.GetSize();
        var lines = ConversationPlayer.Descendants(element).OfType<UiTextLine>().ToList();
        var result = lines
            .Select(x => string.Concat(ConversationPlayer.Descendants(x).OfType<UiTextBlock>().Select(y => y.Block.Text)))
            .ToList();
        Assert.All(lines.Zip(result), x => Assert.True(x.First.Width <= width || !x.Second.Any(y => y is ' ' or '-'), x.Second));
        element.Remove();
        return result;
    }

    static List<TextBlock> Blocks(HeadlessGame game, string text, int width) => Blocks(game, game.Exchange.Resolve<ITextFormatter>().Format(text), width);
    static List<TextBlock> Blocks(HeadlessGame game, IText text, int width)
    {
        var element = new UiText(text, width);
        game.Exchange.Attach(element);
        element.GetSize();
        var blocks = ConversationPlayer.Descendants(element).OfType<UiTextBlock>().Select(x => x.Block).ToList();
        element.Remove();
        return blocks;
    }

    [GameDataFact]
    public void LongWordsAreBrokenTest()
    {
        var game = new HeadlessGame();
        int Width(string text) => (int)game.Exchange.Resolve<UAlbion.Game.Entities.ITextManager>().Measure(new TextBlock(text)).X;
        const string text = "Eine Leucht|erschei|nung.";
        int first = Width("Eine") + Width(" ");

        Assert.Equal(["Eine Leuchterscheinung."], Lines(game, text, 300));
        Assert.Equal(["Eine Leuchterschei-", "nung."], Lines(game, text, first + Width("Leuchterschei-")));
        Assert.Equal(["Eine Leucht-", "erscheinung."], Lines(game, text, first + Width("Leuchterschei-") - 1));
        Assert.Equal(["Eine ", "Leuchter-", "scheinung."], Lines(game, "Eine Leuchter|scheinung.", first + Width("Leuchter-") - 1));
        Assert.Equal(["Leucht-", "erschei-", "nung."], Lines(game, "Leucht|erschei|nung.", Width("erschei-")));
        Assert.Equal(["be-", "greifen"], Lines(game, "be~greifen", Width("greifen")));
        Assert.Equal(["Unteilbarkeit"], Lines(game, "Unteilbarkeit", 20)); // Better too long than not at all
        Assert.Equal(Width("Leuchterscheinung"), Width($"Leucht{Tokeniser.SoftHyphen}erscheinung"));

        Assert.Equal(["Dji-", "Kas"], Lines(game, "Dji-Kas", Width("Dji-Kas") - 1));
        Assert.Equal(["er/", "sie"], Lines(game, "er/sie", Width("er/sie") - 1));
        Assert.Equal(["a ", "10/20"], Lines(game, "a 10/20", Width("a") + Width(" ") + Width("10/"))); // Numbers stay together
        Assert.Equal(["a ", "-5"], Lines(game, "a -5", Width("a") + Width(" ") + Width("-")));
        Assert.Equal(["Eine", "", "Leucht-", "erscheinung"], Lines(game, "Eine^^Leucht|erscheinung", Width("erscheinung")).Select(x => x.TrimEnd()));
        Assert.Equal(["one two"], Lines(game, "one two ", Width("one") + Width(" ") + Width("two") + Width(" ")));
        // The rest of a broken word and what comes behind an empty line look like the text before
        var blocks = Blocks(game, "{INK 006}{CNTR}{FAT }Leucht|erscheinung^^erneut", Width("erscheinung") + 12);
        Assert.Equal(["Leucht-", "erscheinung", "erneut"], blocks.Select(x => x.Text));
        Assert.All(blocks, x => Assert.Equal((Base.Ink.YellowOrange, TextStyle.Fat, TextAlignment.Center), ((Base.Ink)x.InkId.Id, x.Style, x.Alignment)));
        Assert.Equal(["Leuchterscheinung"], Blocks(game, game.Exchange.Resolve<ITextFormatter>().NoWrap().Format("Leucht|erscheinung"), Width("Leucht-") + 5).Select(x => x.Text.Replace($"{Tokeniser.SoftHyphen}", "", StringComparison.Ordinal))); // Buttons stay on one line
        Assert.Equal(["a-b-c"], Blocks(game, game.Exchange.Resolve<ITextFormatter>().NoWrap().Format("a-b-c"), Width("a-") + 2).Select(x => x.Text));
        Assert.Equal(["one two", "three"], Lines(game, "one two three", Width("one") + Width(" ") + Width("two")));
    }

    [GameDataFact]
    public void CodesOfOtherEditionsTest()
    {
        var game = new HeadlessGame();
        var formatter = game.Exchange.Resolve<ITextFormatter>();
        string Format(string text, SheetId who = default)
        {
            var blocks = formatter.Format(text, [(Token.Subject, game.Assets.LoadSheet(who.IsNone ? Base.PartySheet.Tom : who))]).GetBlocks().ToList();
            return $"{string.Concat(blocks.Select(x => x.Text))} {string.Join(' ', blocks.SelectMany(x => x.Words).Select(x => x.Id))}";
        }

        var trii = game.Assets.LoadStringSafe(Word(AllWords(game.Assets).First(x => x >= 500)));
        int number = game.Exchange.Resolve<IWordLookup>().Parse(trii).Id;
        var lower = string.Concat(trii.Select((c, i) => i == 0 ? c : char.ToLowerInvariant(c)));
        Assert.Equal($"ab {number}", Format($"a{{WORD{trii}}}b"));
        Assert.Equal($"ab {number}", Format($"a{{WORT{trii}}}b"));
        Assert.Equal($"ab {number}", Format($"a{{{lower}}}b"));
        Assert.Equal("ab ", Format("a{WORDnobody knows}b")); // Nobody ever sees a marker
        Assert.Equal("ab ", Format("a{WRNR----}b"));
        Assert.Equal($"{game.Assets.LoadStringSafe(Base.SystemText.Meta_HerDative)} ", Format("{HIM2}", Base.PartySheet.Sira));
    }

    /// <summary>
    /// The original compares what was typed with the words letter by letter: it is one word or none (Search_word_in_dictionary). Two that share a form when nobody cares for
    /// umlauts, or a word of the English edition, are only a choice for the partner in a translation, and not in a language with texts of its own
    /// </summary>
    [GameDataTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatIsTypedIsOneWordHereTest(bool isOriginal)
    {
        BuildMod(isOriginal);
        Write("system.json", new Dictionary<int, string> { [702] = "aa" });
        Write("words2.json", new Dictionary<int, string> { [600] = "Bär", [601] = "Bar", [602] = "qwert", [603] = "qwerts" });
        var words = Load(Language).Resolve<IWordLookup>();
        int[][] Groups(string typed) => words.ParseAll(typed).Select(x => x.Select(y => y.Id).ToArray()).ToArray();
        Assert.Equal(isOriginal ? [[601]] : new int[][] { [601], [600] }, Groups("bar")); // Whoever has no umlauts on his keys can mean both
        Assert.Equal(isOriginal ? [[600]] : new int[][] { [600], [601] }, Groups("BÄR"));
        Assert.Equal([[602]], Groups("Qwert"));
        Assert.Equal([[603]], Groups("qwerts"));
        Assert.Empty(Groups("qwer"));
        foreach (var typed in new[] { "bar", "bär", "qwert" })
            Assert.Equal(words.Parse(typed).Id, Groups(typed)[0][0]);
    }

    // ---- With the texts of the installed game

    static HeadlessGame Start(string language)
    {
        var game = new HeadlessGame();
        game.Exchange.Raise(new SetLanguageEvent(language), null);
        game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20));
        return game;
    }

    [EditionTheory]
    [InlineData("GERMAN", "Deutsch")]
    [InlineData("FRENCH", "Français")]
    public void LanguageIsOfferedTest(string language, string name)
    {
        var game = new HeadlessGame();
        Assert.Contains(language, Offered(game.Exchange));
        var before = game.Assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame);
        var menu = new OptionsMenu();
        game.Exchange.Attach(menu);
        menu.GetSize();
        var button = ConversationPlayer.Descendants(menu).OfType<Game.Gui.Controls.Button>()
            .Single(x => ConversationPlayer.Descendants(x).OfType<UiTextBlock>().Any(y => y.Block.Text == name));
        button.Receive(new HoverEvent(), null);
        button.Receive(new UiLeftClickEvent(), null);
        button.Receive(new UiLeftReleaseEvent(), null);
        Assert.Equal(language, UAlbion.Game.V.User.Gameplay.Language.Read(game.Exchange.Resolve<Api.Settings.ISettings>()));
        Assert.NotEqual(before, game.Assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame));
    }

    static IEnumerable<(IEventSet Set, IEvent Event)> AllEvents(IAssetManager assets)
    {
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet))
            if (assets.LoadEventSet(id) is { } set)
                foreach (var node in set.Events)
                    yield return (set, node.Event);
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
            if (assets.LoadMap(id) is { } map)
                foreach (var node in map.Events)
                    yield return (map, node.Event);
    }

    static StringId GetText(IEventSet set, IEvent e) => e switch
    {
        TextEvent text => text.ToId(set.StringSetId),
        _ => default
    };

    /// <summary>
    /// There is only one set of maps and events for all languages, that of the English edition. Whatever it says has to be there in the
    /// language, with the same answers to choose from.
    /// </summary>
    [EditionTheory]
    [InlineData("GERMAN")]
    [InlineData("FRENCH")]
    public void EverythingThatIsSaidIsThereTest(string language)
    {
        var assets = Load("ENGLISH").Resolve<IAssetManager>();
        var texts = AllEvents(assets).Select(x => GetText(x.Set, x.Event)).Where(x => !x.Id.IsNone).Distinct().ToList();
        static string Answers(string text) => string.Join(' ', Tokeniser.Tokenise(text).Where(x => x.Token == Token.Block).Select(x => (int)x.Argument).Order());
        var english = texts.ToDictionary(x => x, x => assets.LoadStringRaw(x));
        Assert.True(english.Values.Count(x => !string.IsNullOrWhiteSpace(x)) > 8000);

        var applier = new Func<StringId, string>(x => ((IStringSet)Applier(language).LoadAssetCached(x.Id, language))?.GetString(x));
        var missing = new List<string>();
        foreach (var (id, text) in english.Where(x => !string.IsNullOrWhiteSpace(x.Value) && x.Value != "test"))
        {
            var own = applier(id);
            if (string.IsNullOrWhiteSpace(own) || Answers(own) != Answers(text))
                missing.Add($"{id.Id}:{id.SubId}");
        }

        Assert.Empty(missing);
    }

    ModApplier _applier;
    ModApplier Applier(string language)
    {
        if (_applier != null)
            return _applier;
        var disk = new FileSystem(GameDataFactAttribute.BasePath);
        var converter = new AssetConverter("ualbion-tests", AssetMapping.Global, disk, new FormatJsonUtil(), ["Albion"], "Unpacked");
        Assert.Contains(language, converter.DiscoverLanguages());
        return _applier = (ModApplier)typeof(AssetConverter).GetField("_from", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(converter);
    }

    /// <summary>All texts can be shown: every letter is in the font, every code means something, every marker leads to a word</summary>
    [EditionTheory]
    [InlineData("GERMAN")]
    [InlineData("FRENCH")]
    public void EveryLetterAndCodeTest(string language)
    {
        var exchange = Load(language);
        var assets = exchange.Resolve<IAssetManager>();
        var words = exchange.Resolve<IWordLookup>();
        Assert.Empty(new[] { Base.Font.Regular, Base.Font.Bold }.SelectMany(font => AllTexts(assets)
            .SelectMany(x => Tokeniser.Tokenise(x.Text).Where(y => y.Token == Token.Text).SelectMany(y => (string)y.Argument))
            .Distinct()
            .Where(x => x is not (' ' or Tokeniser.SoftHyphen or '\r' or '\n') && !assets.LoadFont(font, Base.Ink.White).SupportsCharacter(x))));

        var unknown = AllTexts(assets)
            .SelectMany(x => Tokeniser.Tokenise(x.Text).Where(y => y.Token == Token.Word && words.ParseMarker((string)y.Argument).IsNone).Select(y => $"{x.Id} {y.Argument}"))
            .ToList();
        Assert.Equal(language == "FRENCH" ? 1 : 0, unknown.Count); // One is in German there, with a damaged letter
    }

    static IEnumerable<(AssetId Id, string Text)> AllTexts(IAssetManager assets)
    {
        foreach (var type in new[] { AssetType.EventText, AssetType.MapText })
            foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(type).Where(x => x.Id is not (3 or 390))) // Nobody ever sees these two
                if (assets.LoadStringSet((StringSetId)id, null) is { } set)
                    for (ushort i = 0; i < set.Count; i++)
                        yield return (id, set.GetString(new StringId((StringSetId)id, i)) ?? "");
        foreach (var type in new[] { AssetType.Text, AssetType.ItemName, AssetType.Word })
            foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(type))
                yield return (id, assets.LoadStringRaw((TextId)id) ?? "");
    }

    /// <summary>Nothing of the interface is empty or in English, but for what is spelled alike</summary>
    [EditionTheory]
    [InlineData("GERMAN")]
    [InlineData("FRENCH")]
    public void SystemTextsTest(string language)
    {
        var assets = Load(language).Resolve<IAssetManager>();
        var ids = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Text).Concat(AssetMapping.Global.EnumerateAssetsOfType(AssetType.ItemName)).ToList();
        var same = new List<string>();
        List<string> names = ["Kamulos", "Cantos", "Bump", "gold", "LP"];
        foreach (var id in ids)
        {
            var english = assets.LoadStringRaw((TextId)id, "ENGLISH");
            if (string.IsNullOrWhiteSpace(english))
                continue;

            var own = assets.LoadStringRaw((TextId)id);
            Assert.False(string.IsNullOrWhiteSpace(own), id.ToString());
            Assert.Equal(Parameters(english), Parameters(own));
            if (own == english && GameTextOf(own) is var words && words.Contains(' ', StringComparison.Ordinal) && !names.Exists(x => words.Contains(x, StringComparison.Ordinal)))
                same.Add($"{id}: {own}");
        }

        Assert.True(same.Count == 0, string.Join('\n', same));
        static string Parameters(string text) => string.Concat(Tokeniser.Tokenise(text).Where(x => x.Token == Token.Parameter).Select(x => x.Argument));
        static string GameTextOf(string text) => string.Concat(Tokeniser.Tokenise(text).Where(x => x.Token == Token.Text).Select(x => x.Argument)).Trim();
    }

    /// <summary>
    /// The English edition has one word for "Secu" and "Secus", so nobody ever hears the second answer of Priver there. The German and the
    /// French one have two. Everybody else gives the same answer to the words that are one in one edition and two in another.
    /// </summary>
    [EditionTheory]
    [InlineData("GERMAN")]
    [InlineData("FRENCH")]
    public void EveryWordHasItsOwnAnswerTest(string language)
    {
        const int first = 700, second = 710;
        SheetId partner = Base.NpcSheet.ColonelPriver2;
        List<string> Ask(string words, int word)
        {
            var game = Start(words);
            return EventCoverageTests.Talk(game, partner, BlockId.QueryWord, game.Assets.LoadStringSafe(Word(word)));
        }

        Assert.Equal(Ask("ENGLISH", first), Ask("ENGLISH", second));
        Assert.NotEqual(Ask(language, first), Ask(language, second));
    }

    /// <summary>A game saved in one language goes on in another: the same numbers stand for the words that have been talked about</summary>
    [EditionTheory]
    [InlineData("GERMAN")]
    [InlineData("FRENCH")]
    public void SavedGamesFitAllLanguagesTest(string language)
    {
        var exchange = Load("ENGLISH");
        var words = exchange.Resolve<IWordLookup>();
        var numbers = AllWords(exchange.Resolve<IAssetManager>()).Select(x => (x, words.GetMergedIndex(Word(x)))).ToList();
        Assert.True(numbers.Count > 500);
        exchange.Raise(new SetLanguageEvent(language), null);
        Assert.Equal(numbers, numbers.Select(x => (x.x, words.GetMergedIndex(Word(x.x)))));
    }

    /// <summary>Whatever anybody has an answer to can be typed in the language</summary>
    [EditionTheory]
    [InlineData("GERMAN")]
    [InlineData("FRENCH")]
    public void EveryAnsweredWordCanBeTypedTest(string language)
    {
        var exchange = Load(language);
        var assets = exchange.Resolve<IAssetManager>();
        var words = exchange.Resolve<IWordLookup>();
        var answered = AllEvents(assets).Select(x => x.Event).OfType<ActionEvent>().Where(x => x.ActionType == ActionType.Word).Select(x => (WordId)x.Argument).Distinct().ToList();
        Assert.True(answered.Count > 400);
        Assert.Empty(answered.Where(x => !words.GetMeanings(words.Parse(assets.LoadStringSafe(x))).SelectMany(y => y).Contains(x)));
        Assert.Empty(answered.Where(x => words.Parse(WordLookup.WithoutAccents(assets.LoadStringSafe(x)).Replace("ß", "ss", StringComparison.Ordinal)).IsNone));
    }

    /// <summary>A film of another language only if it is there, and the animation at the end</summary>
    [EditionTheory]
    [InlineData("GERMAN")]
    [InlineData("FRENCH")]
    public void FilmsTest(string language)
    {
        var exchange = Load("ENGLISH");
        var applier = exchange.Resolve<IModApplier>();
        foreach (var film in new[] { Base.Video.Intro, Base.Video.Credits })
        {
            var id = AssetId.From(film);
            var name = film.ToString().ToUpperInvariant();
            Assert.Equal($"Albion/CD/VIDEO/{name}.SMK", applier.GetAssetInfo(id, "ENGLISH").Filename);
            Assert.Equal($"Albion/CD/VIDEO/{language}/{name}.SMK", applier.GetAssetInfo(id, language).Filename);
            if (!File.Exists(Path.Combine(GameDataFactAttribute.BasePath, "ALBION", "CD", "VIDEO", $"{name}.SMK")))
                continue;

            var node = applier.LoadAssetAndNode(id, language).Node;
            bool isThere = File.Exists(Path.Combine(GameDataFactAttribute.BasePath, "ALBION", "CD", "VIDEO", language, $"{name}.SMK"));
            Assert.Equal(isThere ? $"Albion/CD/VIDEO/{language}/{name}.SMK" : $"Albion/CD/VIDEO/{name}.SMK", node.Filename);
        }

        var end = AssetId.From(Base.Video.Endgame4);
        Assert.Contains(language, applier.LoadAssetAndNode(end, language).Node.Filename, StringComparison.Ordinal);
        var assets = exchange.Resolve<IAssetManager>();
        var english = assets.LoadVideo(Base.Video.Endgame4);
        exchange.Raise(new SetLanguageEvent(language), null);
        Assert.NotNull(assets.LoadVideo(Base.Video.Endgame4));
        Assert.NotSame(english, assets.LoadVideo(Base.Video.Endgame4));
    }

    [GameDataFact]
    public void OwnTextsAreCompleteTest()
    {
        var assets = Load("ENGLISH").Resolve<IAssetManager>();
        foreach (var language in new[] { "GERMAN", "FRENCH" })
        {
            var own = (IStringSet)Load(language).Resolve<IModApplier>().LoadAsset(AssetId.From(Base.Special.UAlbionStrings), language);
            foreach (var text in Enum.GetValues<Base.UAlbionString>())
            {
                var id = new StringId(new StringSetId(AssetType.Special, AssetId.From(Base.Special.UAlbionStrings).Id), (ushort)text);
                Assert.False(string.IsNullOrWhiteSpace(own.GetString(id)), $"{language} {text}");
            }

            Assert.NotEqual(assets.LoadStringSafe(Base.UAlbionString.CannotSaveNow), own.GetString(new StringId(StringSetId.None, (ushort)Base.UAlbionString.CannotSaveNow)));
        }
    }
}
