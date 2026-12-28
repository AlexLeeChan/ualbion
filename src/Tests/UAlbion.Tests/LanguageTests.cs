using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Game;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;
using Rectangle = UAlbion.Core.Rectangle;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// A translation on top of the original texts. The frame of the Czech mod is filled with invented texts in a folder of its own.
/// </summary>
[Collection(GameDataCollection.Name)]
public sealed class LanguageTests : IDisposable
{
    const string Czech = "CZECH";
    const string TestMod = "_LanguageTest"; // Nothing with such a name gets into the repository
    readonly string _folder = GameDataFactAttribute.BasePath == null ? null : Path.Combine(GameDataFactAttribute.BasePath, "mods", TestMod);
    readonly List<string> _log = [];

    public void Dispose()
    {
        HeadlessGame.Mods = ["Albion"];
        if (_folder != null && Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    void Write(string file, object texts)
    {
        var path = Path.Combine(_folder, "Texts", file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(texts));
    }

    void BuildMod()
    {
        Dispose();
        Directory.CreateDirectory(_folder);
        foreach (var file in Directory.GetFiles(Path.Combine(_folder, "..", "Czech"), "*.json"))
            File.Copy(file, Path.Combine(_folder, Path.GetFileName(file)));
        HeadlessGame.Mods = ["Albion", TestMod];
    }

    EventExchange Load(string language = Czech)
    {
        var exchange = HeadlessGame.LoadAssets();
        exchange.Attach(new LogWatcher(_log));
        if (language != null)
            exchange.Raise(new SetLanguageEvent(language), null);
        return exchange;
    }

    class LogWatcher : Component
    {
        public LogWatcher(List<string> log) => On<LogEvent>(e => log.Add(e.Message));
    }

    static IEnumerable<string> Offered(EventExchange exchange) => exchange.Resolve<IModApplier>().AvailableLanguages.Select(x => x.Id);
    static WordId Word(int id) => new(AssetType.Word, id);

    [GameDataFact]
    public void OnlyLanguagesWithTextsAreOfferedTest()
    {
        Assert.Equal(["ENGLISH"], Offered(Load(null)).Except(["FRENCH", "GERMAN"])); // These depend on the edition
        BuildMod();
        Assert.DoesNotContain(Czech, Offered(Load(null))); // Only the frame
        Write("system.json", new Dictionary<int, string> { [702] = "Žluťoučký kůň" });
        Assert.Contains(Czech, Offered(Load(null)));
        Assert.Equal("Žluťoučký kůň", Load().Resolve<IAssetManager>().LoadStringSafe(Base.SystemText.MainMenu_NewGame));
    }

    [GameDataFact]
    public void WhatIsMissingStaysInTheOriginalLanguageTest()
    {
        var english = Load(null).Resolve<IAssetManager>();
        const int map = 300, eventSet = 3;
        var mapText = (StringSetId)new AssetId(AssetType.MapText, map);
        var otherMap = (StringSetId)new AssetId(AssetType.MapText, 110);
        var eventText = (StringSetId)new AssetId(AssetType.EventText, eventSet);
        var item = english.LoadStringSafe(Base.ItemName.Pistol);
        var loadGame = english.LoadStringSafe(Base.SystemText.MainMenu_LoadGame);
        var plain = Enumerable.Range(0, 80).Select(x => english.LoadStringSafe(new StringId(mapText, (ushort)x))).ToList();
        var other = english.LoadStringSafe(new StringId(otherMap, 1));
        var talk = english.LoadStringSafe(new StringId(eventText, 1));

        BuildMod();
        Write("system.json", new Dictionary<int, string> { [702] = "aa", [704] = " " });
        Write("MapText/300.json", new Dictionary<int, string> { [2] = "bb" });
        Write("EventText/003.json", new Dictionary<int, string> { [0] = "cc" });
        var assets = Load().Resolve<IAssetManager>();

        Assert.Equal("aa", assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame));
        Assert.Equal(loadGame, assets.LoadStringSafe(Base.SystemText.MainMenu_LoadGame)); // An empty text is none
        Assert.Equal(item, assets.LoadStringSafe(Base.ItemName.Pistol)); // Without a file
        Assert.Equal(other, assets.LoadStringSafe(new StringId(otherMap, 1)));
        Assert.Equal(talk, assets.LoadStringSafe(new StringId(eventText, 1)));
        Assert.Equal("cc", assets.LoadStringSafe(new StringId(eventText, 0)));
        plain[2] = "bb";
        Assert.Equal(plain, Enumerable.Range(0, 80).Select(x => assets.LoadStringSafe(new StringId(mapText, (ushort)x))));
        Assert.Contains(_log, x => x.Contains("MapText", StringComparison.Ordinal) && x.Contains("1, 3-", StringComparison.Ordinal));
        Assert.Contains(_log, x => x.Contains("nothing is translated", StringComparison.Ordinal));
    }

    /// <summary>Pictures with letters: in their language only, as large as the ones around them, and changed at once</summary>
    [GameDataFact]
    public void PicturesOfALanguageTest()
    {
        var hd = _folder + "HD";
        try
        {
            BuildMod();
            Write("system.json", new Dictionary<int, string> { [702] = "aa" });
            Draw(Path.Combine(_folder, "Texts", "Pictures", "x1"), 10, 1);
            Draw(Path.Combine(_folder, "Texts", "Pictures", "x4"), 10, 4);
            var exchange = Load("ENGLISH");
            Assert.Equal((56, 1), Size(exchange)); // The original
            exchange.Raise(new SetLanguageEvent(Czech), null);
            Assert.Equal((10, 1), Size(exchange));
            exchange.Raise(new SetLanguageEvent("ENGLISH"), null);
            Assert.Equal((56, 1), Size(exchange));

            Draw(Path.Combine(hd, "Core"), 56, 4);
            File.WriteAllText(Path.Combine(hd, "modinfo.json"), $$"""{ "Name": "{{TestMod}}HD", "Version": "1.0.0", "Dependencies": [ "Albion" ], "InheritTypeConfigFrom": "Base", "AssetConfig": "assets.json" }""");
            File.WriteAllText(Path.Combine(hd, "assets.json"), """{ "coregfx.0-*": { "Files": { "Core": {} }, "Loader": "png8", "Container": "dir", "Pattern": "{id}_{frame}_{name}.png", "Palette": "pal.0", "LogicalScale": 4 } }""");
            HeadlessGame.Mods = ["Albion", TestMod + "HD", TestMod];
            Assert.Equal((56, 4), Size(Load("ENGLISH")));
            Assert.Equal((10, 4), Size(Load()));

            Directory.Delete(Path.Combine(_folder, "Texts", "Pictures"), true);
            Assert.Equal((56, 4), Size(Load())); // Without the translation the others stay
        }
        finally
        {
            if (Directory.Exists(hd))
                Directory.Delete(hd, true);
        }

        static (int Width, int Scale) Size(EventExchange exchange)
        {
            var picture = exchange.Resolve<IAssetManager>().LoadTexture((SpriteId)Base.CoreGfx.UiExitButton);
            return ((int)picture.LogicalSize().X, (int)TextureScale.Get(picture));
        }

        static void Draw(string folder, int width, int scale)
        {
            Directory.CreateDirectory(folder);
            using var image = new Image<Rgba32>(width * scale, 16 * scale, new Rgba32(255, 255, 255));
            image.SaveAsPng(Path.Combine(folder, "37_0_UiExitButton.png"));
        }
    }

    [GameDataFact]
    public void LanguagesInACircleTest()
    {
        BuildMod();
        File.WriteAllText(Path.Combine(_folder, "types.json"), """{ "Languages": { "CZECH": { "Fallback": "ENGLISH" }, "ENGLISH": { "Fallback": "CZECH" } } }""");
        var assets = Load().Resolve<IAssetManager>();
        Assert.NotEmpty(assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame));
        Assert.Null(assets.LoadStringSet(new StringSetId(AssetType.EventText, 32), null)); // Nobody has it
        Assert.True(assets.LoadStringSafe(Word(529)).Length > 0);
    }

    [GameDataFact]
    public void ALanguageThatIsGoneTest()
    {
        var assets = Load("KLINGON").Resolve<IAssetManager>(); // The settings are those of the time when there was a mod for it
        Assert.DoesNotContain("MISSING", assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame), StringComparison.Ordinal);
        Assert.NotEmpty(assets.LoadCharacterName(assets.LoadSheet(Base.PartySheet.Tom)));
        Assert.True(assets.LoadStringSet(new StringSetId(AssetType.EventText, 183), null)?.Count > 0); // A conversation asks for the whole set
    }

    [GameDataFact]
    public void ChangeWhileTheGameRunsTest()
    {
        BuildMod();
        Write("system.json", new Dictionary<int, string> { [702] = "aa" });
        Write("words2.json", new Dictionary<int, string> { [529] = "Jirin" });
        Write("names.json", new Dictionary<string, string> { ["PartySheet.1"] = "Tomáš", ["NpcSheet.5"] = "Řehoř" });
        var exchange = Load(null);
        var assets = exchange.Resolve<IAssetManager>();
        var tom = assets.LoadSheet(Base.PartySheet.Tom);
        var picture = assets.LoadTexture((SpriteId)Base.CoreGfx.Cursor);
        var english = (assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame), assets.LoadStringSafe(Word(529)), assets.LoadCharacterName(tom));

        for (int i = 0; i < 2; i++) // There and back
        {
            exchange.Raise(new SetLanguageEvent(Czech), null);
            Assert.Equal(("aa", "Jirin", "Tomáš"), (assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame), assets.LoadStringSafe(Word(529)), assets.LoadCharacterName(tom)));
            exchange.Raise(new SetLanguageEvent("ENGLISH"), null);
            Assert.Equal(english, (assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame), assets.LoadStringSafe(Word(529)), assets.LoadCharacterName(tom)));
        }

        Assert.Same(picture, assets.LoadTexture((SpriteId)Base.CoreGfx.Cursor)); // Pictures aren't loaded again
    }

    static List<string> Texts(IComponent component) => ConversationPlayer.Descendants(component)
        .OfType<UiTextLine>()
        .Select(x => string.Concat(ConversationPlayer.Descendants(x).OfType<UiTextBlock>().Select(y => y.Block.Text)))
        .ToList();

    static bool HasOtherEditions(HeadlessGame game) => Offered(game.Exchange).Count() > 1; // The owner may have German and French
    static string Language(HeadlessGame game) => V.User.Gameplay.Language.Read(game.Exchange.Resolve<Api.Settings.ISettings>());

    [GameDataFact]
    public void ClassicOptionsTest()
    {
        var game = new HeadlessGame();
        var menu = new OptionsMenu();
        game.Exchange.Attach(menu);
        menu.GetSize();
        var before = Texts(menu);
        Assert.Equal(HasOtherEditions(game), before.Contains("English")); // Otherwise there is nothing to choose
        menu.Remove();

        BuildMod();
        Write("system.json", new Dictionary<int, string> { [741] = "Hudba" });
        Write("ualbion.json", new Dictionary<int, string> { [27] = "Zobrazení" });
        game = new HeadlessGame();
        menu = new OptionsMenu();
        game.Exchange.Attach(menu);
        menu.GetSize();
        Assert.Contains(Texts(menu), x => x.StartsWith("Display: ", StringComparison.Ordinal));
        Click("Čeština");
        Assert.Equal(Czech, Language(game));
        Assert.Contains(Texts(menu), x => x.StartsWith("Zobrazení: ", StringComparison.Ordinal));
        Assert.Contains("Hudba", Texts(menu));
        Assert.Contains(before[^1], Texts(menu)); // Not translated
        Click("English");
        Assert.Equal("ENGLISH", Language(game));
        Assert.DoesNotContain("Hudba", Texts(menu));
        Assert.Contains(Texts(menu), x => x.StartsWith("Display: ", StringComparison.Ordinal));

        void Click(string text)
        {
            var button = ConversationPlayer.Descendants(menu).OfType<Button>().Single(x => Texts(x).Contains(text));
            Assert.False(button.IsPressed); // The other one is the current language
            Assert.Single(ConversationPlayer.Descendants(menu).OfType<Button>(), x => x.IsPressed);
            button.Receive(new HoverEvent(), null);
            button.Receive(new UiLeftClickEvent(), null);
            button.Receive(new UiLeftReleaseEvent(), null);
            menu.GetSize();
        }
    }

    [GameDataFact]
    public void ExtrasTest()
    {
        BuildMod();
        Write("system.json", new Dictionary<int, string> { [741] = "Hudba" });
        Write("ualbion.json", new Dictionary<int, string> { [6] = "Úpravy", [8] = "Hladké", [18] = "ano", [19] = "ne" });
        var game = new HeadlessGame();
        var menu = new ExtrasMenu();
        game.Exchange.Attach(menu);
        menu.GetSize();
        Assert.Contains("Extras / Customisation", Texts(menu));
        Assert.Contains(Texts(menu), x => x is "Smooth textures: On" or "Smooth textures: Off");
        game.Exchange.Raise(new SetLanguageEvent(Czech), null);
        menu.GetSize();
        Assert.Contains("Úpravy", Texts(menu));
        Assert.Contains(Texts(menu), x => x is "Hladké: ano" or "Hladké: ne");
    }

    [GameDataFact]
    public void AgeTest()
    {
        var game = new HeadlessGame();
        game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20));
        var page = new Game.Gui.Inventory.InventorySummaryPage(Base.PartyMember.Tom);
        game.Exchange.Attach(page);
        foreach (var text in ConversationPlayer.Descendants(page).OfType<UiText>().ToList())
            text.GetSize();
        Assert.Contains($" {game.State.GetSheet(Base.PartySheet.Tom).Age.Current} years old", string.Join(' ', Texts(page)), StringComparison.Ordinal); // And not "[28/80]"
    }

    // Shows its entries, which are only drawn as pictures otherwise
    class OpenOptions : ModernOptionsMenu
    {
        public IEnumerable<string> Labels => Widgets.Select(x => x.Label);
        public void Press(string label) => Widgets.Single(x => x.Label == label).Action();
        public IEnumerable<Rectangle> Places => Widgets.Where(x => x.Action != null || x.GetInt != null || x.GetBool != null).Select(x => x.Rect);
    }

    [GameDataFact]
    public void ModernOptionsTest()
    {
        var game = new HeadlessGame();
        var menu = new OpenOptions();
        game.Exchange.Attach(menu);
        Assert.Equal(HasOtherEditions(game), menu.Labels.Contains("English"));
        menu.Remove();

        BuildMod();
        Write("system.json", new Dictionary<int, string> { [741] = "Hudba" });
        Write("ualbion.json", new Dictionary<int, string> { [0] = "Jazyk čeština" });
        game = new HeadlessGame();
        menu = new OpenOptions();
        game.Exchange.Attach(menu);
        Assert.Contains("LANGUAGE", menu.Labels);
        menu.Render(new Rectangle(0, 0, 360, 240), 1, null);
        var window = game.Exchange.Resolve<IGameWindow>();
        Assert.True(menu.Places.Count() >= 6); // Four sliders, the language, and the way out
        Assert.All(menu.Places, x => Assert.InRange(x.Bottom, 1, window.PixelHeight)); // Nothing falls off the screen
        Assert.Equal(menu.Places.Count(), menu.Places.Select(x => x.Y).Distinct().Count());
        PressUntil(Czech);
        Assert.Equal(Czech, Language(game));
        Assert.Contains("JAZYK ČEŠTINA", menu.Labels);
        Assert.Contains("Hudba", menu.Labels);
        PressUntil("ENGLISH");
        Assert.Equal("ENGLISH", Language(game));
        Assert.DoesNotContain("Hudba", menu.Labels);

        void PressUntil(string language) // One button that goes through all of them
        {
            var all = game.Exchange.Resolve<IModApplier>().AvailableLanguages.ToDictionary(x => x.Id, x => x.DisplayName);
            for (int i = 0; i < all.Count && Language(game) != language; i++)
                menu.Press(all[Language(game)]);
        }
    }

    [GameDataFact]
    public void HiddenTextsChangeTooTest()
    {
        BuildMod();
        Write("system.json", new Dictionary<int, string> { [741] = "Hudba" });
        var game = new HeadlessGame();
        var text = new UiTextBuilder(Base.SystemText.Options_MusicVolume);
        var container = new Container("Window", text);
        game.Exchange.Attach(container);
        text.GetSize();
        Assert.DoesNotContain("Hudba", Texts(container));
        container.Remove();
        game.Exchange.Raise(new SetLanguageEvent(Czech), null);
        game.Exchange.Attach(container);
        text.GetSize();
        Assert.Equal(["Hudba"], Texts(container));
    }

    [GameDataFact]
    public void GenderTest()
    {
        var game = new HeadlessGame();
        var formatter = game.Exchange.Resolve<ITextFormatter>();
        string Format(string text, SheetId who) => string.Concat(formatter
            .Format(text, [(Token.Subject, game.Assets.LoadSheet(who))])
            .GetBlocks().Select(x => x.Text));

        Assert.Equal("Tom byl unaven.", Format("{SUBJ}{NAME} {GEND byl|byla|bylo} unaven{GEND |a|o}.", Base.PartySheet.Tom));
        Assert.Equal("Sira byla unavena.", Format("{SUBJ}{NAME} {GEND byl|byla|bylo} unaven{GEND |a|o}.", Base.PartySheet.Sira));
        Assert.Equal("Sira x", Format("{SUBJ}{NAME} {GEND x}", Base.PartySheet.Sira)); // Too few
    }

    static List<WordId> Numbers(IWordLookup words, WordId word) => words.GetMeanings(word).SelectMany(x => x).ToList();
    static bool IsMissing(string text) => string.IsNullOrWhiteSpace(text) || text.StartsWith('!');

    /// <summary>The spelling decides in the original what is one word. A translation can have less or more spellings, but it must not change what a word leads to.</summary>
    [GameDataFact]
    public void WordsAreFoundInEveryLanguageTest()
    {
        // 527, 639 and 1164 are one word in English. 1185 and 1186 are two, but could be the same in the translation
        var markerOfHerds = Load(null).Resolve<IAssetManager>().LoadStringSafe(Word(503)); // A translation can look like another word of the original
        BuildMod();
        Write("words2.json", new Dictionary<int, string> { [527] = "kouzla", [639] = "magie", [529] = "Jirinár", [612] = "ZÚMI", [562] = markerOfHerds, [503] = "stáda" });
        Write("words3.json", new Dictionary<int, string> { [1164] = "magie", [1185] = "jeskyně", [1186] = "jeskyně" });
        Write("word_forms.json", new Dictionary<int, string> { [529] = "Jirináru|Jirinárem", [1185] = "jeskyni|jeskyní" });

        var exchange = Load("ENGLISH");
        var words = exchange.Resolve<IWordLookup>();
        var numbers = Enumerable.Range(500, 717).Select(Word).ToList();
        var english = numbers.Select(x => words.GetMergedIndex(x)).ToList();
        var markers = numbers.Select(x => exchange.Resolve<IAssetManager>().LoadStringSafe(x)).ToList();
        var meanings = markers.Select(x => IsMissing(x) ? WordId.None : words.ParseMarker(x)).ToList();
        Assert.Equal(numbers.Where((_, i) => !IsMissing(markers[i])), numbers.Where((x, i) => !IsMissing(markers[i]) && Numbers(words, meanings[i]).Contains(x)));
        Assert.Equal([Word(1185)], Numbers(words, Word(1185)));
        Assert.Equal(WordId.None, words.Parse("Jirináru"));
        Assert.True(words.Parse("jirinaar") != WordId.None);

        exchange.Raise(new SetLanguageEvent(Czech), null);
        Assert.Equal(english, numbers.Select(x => words.GetMergedIndex(x))); // Saved games have these numbers
        Assert.Equal(meanings, markers.Select(x => IsMissing(x) ? WordId.None : words.ParseMarker(x))); // The markers stay as they are

        Assert.Equal([Word(527), Word(639), Word(1164)], Numbers(words, words.Parse("kouzla")));
        Assert.Equal([Word(527), Word(639), Word(1164)], Numbers(words, words.Parse("MAGIE")));
        Assert.Equal([Word(1186), Word(1185)], Numbers(words, words.ParseMarker(markers[1186 - 500]))); // Its own meaning first
        Assert.Equal([Word(1185), Word(1186)], Numbers(words, words.Parse("jeskyně")));
        Assert.Equal([Word(1186), Word(1185)], Numbers(words, words.Parse(markers[1186 - 500])));
        foreach (var typed in new[] { "Jirinár", "Jířínár", " JIRINÁR ", "jirinar", "Jirináru", "jirinarem", "Jirinaar" })
            Assert.Equal(Word(529), words.Parse(typed));
        Assert.Equal(Word(612), words.Parse("zúmi"));
        Assert.Equal(Word(1185), words.Parse("jeskyni"));
        Assert.Equal(WordId.None, words.Parse("des kytek"));
        Assert.Equal(Word(503), words.ParseMarker(markerOfHerds));
        Assert.Equal(Word(562), words.Parse(markerOfHerds));
    }

    /// <summary>A whole conversation in both languages: the same word leads to the same answer, saved games don't notice anything</summary>
    [GameDataFact]
    public void ConversationInTwoLanguagesTest()
    {
        List<string> Talk(string word) => EventCoverageTests.Talk(StartGame(), Base.NpcSheet.Riko, BlockId.QueryWord, word);
        HeadlessGame StartGame()
        {
            var game = new HeadlessGame();
            game.Exchange.Raise(new SetLanguageEvent(HeadlessGame.Mods.Length > 1 ? Czech : "ENGLISH"), null);
            game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20));
            return game;
        }

        var english = Talk("RIKO");
        var unknown = Talk("Kočka");
        Assert.NotEqual(english, unknown);
        BuildMod();
        Write("words3.json", new Dictionary<int, string> { [1138] = "Říko" });
        Assert.Equal(english, Talk("ŘÍKO"));
        Assert.Equal(english, Talk("říko"));
        Assert.Equal(english, Talk("riko"));
        Assert.Equal(unknown, Talk("Kočka"));
    }

    /// <summary>Whoever answers two words of the original gives both answers when the translation has one word for them</summary>
    [GameDataFact]
    public void OneWordForTwoAnswersTest()
    {
        // The first ones have two answers at some people, the others one for both
        var pairs = new[] { (570, 540), (639, 638), (509, 511), (727, 728), (736, 742), (1185, 1186), (1187, 1188), (1015, 1016), (503, 619), (1029, 1030) };
        HeadlessGame StartGame(string language)
        {
            var game = new HeadlessGame();
            game.Exchange.Raise(new SetLanguageEvent(language), null);
            game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20));
            return game;
        }

        var assets = Load(null).Resolve<IAssetManager>();
        HashSet<int> Answered(SheetId id) => assets.LoadSheet(id) is not { } sheet ? [] : new[] { sheet.EventSetId, sheet.WordSetId }
            .Where(x => !x.IsNone)
            .SelectMany(x => assets.LoadEventSet(x)?.Events.Select(y => y.Event).OfType<ActionEvent>().Where(y => y.ActionType == ActionType.Word).Select(y => y.Argument.Id) ?? [])
            .ToHashSet();
        var people = AssetMapping.Global.EnumerateAssetsOfType(AssetType.NpcSheet)
            .Select(x => (Id: (SheetId)x, Words: Answered(x)))
            .SelectMany(x => pairs.Where(y => x.Words.Contains(y.Item1) && x.Words.Contains(y.Item2)).Select(y => (x.Id, First: y.Item1, Second: y.Item2)))
            .ToList();
        var spelling = people.Select(x => assets.LoadStringSafe(Word(x.Second))).ToList();
        var words = Load(null).Resolve<IWordLookup>();
        var translation = pairs // As the tool for translators does it: all numbers of a word have the same translation
            .SelectMany(x => words.GetMeanings(Word(x.Item1))[0].Concat(words.GetMeanings(Word(x.Item2))[0]), (pair, word) => (Text: $"slovo {pair.Item1}", word.Id))
            .ToList();

        BuildMod();
        Write("words2.json", translation.Where(x => x.Id < 1000).ToDictionary(x => x.Id, x => x.Text));
        Write("words3.json", translation.Where(x => x.Id >= 1000).ToDictionary(x => x.Id, x => x.Text));
        int different = 0, same = 0;
        for (int i = 0; i < people.Count && (different < 4 || same < 4); i++)
        {
            var (id, first, second) = people[i];
            List<string> Say(string language, string word) => EventCoverageTests.Talk(StartGame(language), id, BlockId.QueryWord, word);
            var answers = (First: Say("ENGLISH", assets.LoadStringSafe(Word(first))), Second: Say("ENGLISH", spelling[i]));
            if (!answers.First.SequenceEqual(answers.Second))
                different++;
            else if (same++ >= 3)
                continue;

            foreach (var typed in new[] { $"slovo {first}", spelling[i] }) // The word of the original still works too
            {
                var said = Say(Czech, typed);
                var lost = answers.First.Concat(answers.Second).Except(said).ToList();
                Assert.True(lost.Count == 0, $"{people[i]} \"{typed}\" lost: {string.Join(" | ", lost)}\nsaid: {string.Join(" | ", said)}");
                Assert.Equal(said.Distinct().Count(), said.Count); // Two words with one answer: once is enough
            }
        }

        Assert.True(different >= 4 && same >= 3, $"{different} {same}");
    }

    /// <summary>
    /// Several words of the original can share a form in a translation. Whoever types it gets the answer of the word that the partner knows,
    /// and the list keeps an entry for each. The original has none of that: there it is one word, known or not.
    /// </summary>
    [GameDataFact]
    public void AFormOfTwoWordsTest()
    {
        const int one = 601, other = 670; // One person knows the first one, another one the second, nobody both
        List<string> Talk(string language, SheetId who, string word)
        {
            var game = new HeadlessGame();
            game.Exchange.Raise(new SetLanguageEvent(language), null);
            game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20));
            return EventCoverageTests.Talk(game, who, BlockId.QueryWord, word);
        }

        var assets = Load(null).Resolve<IAssetManager>();
        var (first, second) = (assets.LoadStringSafe(Word(one)), assets.LoadStringSafe(Word(other)));
        SheetId vrik = Base.NpcSheet.Vrik, bragona = Base.NpcSheet.Bragona, riko = Base.NpcSheet.Riko;
        List<string> English(SheetId who, string word) => Talk("ENGLISH", who, word);
        var (answerOfVrik, answerOfBragona) = (English(vrik, first), English(bragona, second));
        var (vrikDoesNotKnow, rikoDoesNotKnow, vrikDoesNotUnderstand) = (English(vrik, second), English(riko, first), English(vrik, "Qwertz"));
        Assert.NotEqual(answerOfVrik, vrikDoesNotKnow); // As in the original, where two spellings are two words
        Assert.NotEqual(answerOfBragona, English(bragona, first));

        BuildMod();
        Write("words2.json", new Dictionary<int, string> { [one] = "hruška", [other] = "jablko", [602] = "švestka", [603] = "svestka" });
        Write("word_forms.json", new Dictionary<int, string> { [one] = "jablko|řepa", [other] = "hruška|repa" });
        foreach (var typed in new[] { "jablko", "HRUŠKA", "hruska", first, second })
        {
            bool isOriginal = typed == first || typed == second; // These are two words in any language
            Assert.Equal(typed == second ? vrikDoesNotKnow : answerOfVrik, Talk(Czech, vrik, typed));
            Assert.Equal(typed == first ? English(bragona, first) : answerOfBragona, Talk(Czech, bragona, typed));
            Assert.True(isOriginal || Talk(Czech, riko, typed).SequenceEqual(rikoDoesNotKnow), typed);
        }

        Assert.Equal(answerOfVrik, Talk(Czech, vrik, "repa")); // The other one is closer, but he doesn't know it
        Assert.Equal(answerOfBragona, Talk(Czech, bragona, "řepa"));
        Assert.Equal(vrikDoesNotUnderstand, Talk(Czech, vrik, "Qwertz"));

        var words = Load().Resolve<IWordLookup>();
        int[][] Groups(string typed) => words.ParseAll(typed).Select(x => x.Select(y => y.Id).ToArray()).ToArray();
        Assert.Equal([[other, one]], Groups(" Jablko "));
        Assert.Equal([[one, other]], Groups("HRUSKA"));
        Assert.Equal([[one], [other]], Groups("řepa"));
        Assert.Equal([[other], [one]], Groups("repa"));
        Assert.Equal([[602], [603]], Groups("švestka"));
        Assert.Equal([[603], [602]], Groups("svestka"));
        Assert.Equal([[one]], Groups(first));
        Assert.Empty(Groups("qwertz"));
        Assert.Empty(Groups(""));
        foreach (var typed in new[] { "jablko", "hruska", "repa", "švestka", first, second }) // The first one is the one that counts alone
            Assert.Equal(words.Parse(typed).Id, Groups(typed)[0][0]);
        words = Load("ENGLISH").Resolve<IWordLookup>();
        Assert.Equal([[one]], Groups(first));
        Assert.Empty(Groups("jablko"));
    }

    /// <summary>The first answer asks something back. So the second one has to wait until somebody asks again</summary>
    [GameDataFact]
    public void SecondAnswerAfterAQuestionTest()
    {
        BuildMod();
        Write("words3.json", new Dictionary<int, string> { [1185] = "jeskyně", [1186] = "jeskyně" });
        List<string> Ask(int times)
        {
            var game = new HeadlessGame();
            game.Exchange.Raise(new SetLanguageEvent(Czech), null);
            game.Do(new NewGameEvent(Base.Map.TorontoBegin, 20, 20));
            var sheet = game.Assets.LoadSheet(Base.NpcSheet.Riko);
            var set = game.Assets.LoadEventSet(sheet.EventSetId);
            var texts = game.Assets.LoadStringSet(sheet.EventSetId.ToEventText(), null);
            texts.SetString(new StringId(sheet.EventSetId.ToEventText(), 200), "Ptám se zpátky{BLOK010}Ano");
            texts.SetString(new StringId(sheet.EventSetId.ToEventText(), 201), "Druhá odpověď");
            foreach (var (word, text, location) in new[] { (1185, 200, TextLocation.ConversationQuery), (1186, 201, TextLocation.NoPortrait) })
            {
                set.Chains.Add((ushort)set.Events.Count);
                var answer = new EventNode((ushort)(set.Events.Count + 1), new TextEvent((ushort)text, location, SheetId.None));
                set.Events.Add(new EventNode((ushort)set.Events.Count, new ActionEvent(ActionType.Word, 0, Word(word), 1)) { Next = answer });
                set.Events.Add(answer);
            }

            typeof(EventSet).GetMethod("BuildChainMapping", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(set, null);
            return EventCoverageTests.Talk(game, Base.NpcSheet.Riko, BlockId.QueryWord, "jeskyně", times);
        }

        static bool Has(List<string> said, string text) => said.Exists(x => x.Contains(ConversationPlayer.Letters(text), StringComparison.Ordinal));
        var once = Ask(1);
        Assert.True(Has(once, "Ptám se zpátky"));
        Assert.False(Has(once, "Druhá odpověď"));
        var twice = Ask(2);
        Assert.True(Has(twice, "Ptám se zpátky"));
        Assert.True(Has(twice, "Druhá odpověď"));
    }

    /// <summary>Two texts have a wrong code in English: a colour that doesn't exist, and a name where the fat letters should end</summary>
    [GameDataFact]
    public void WrongCodesTest()
    {
        var game = new HeadlessGame();
        var sign = new StringId(new StringSetId(AssetType.MapText, 110), 17);
        var threat = new StringId(new StringSetId(AssetType.EventText, 312), 8);
        Assert.Equal([sign, threat], Game.Assets.OriginalTextFaults.Texts);

        string Codes(StringId id) => string.Concat(System.Text.RegularExpressions.Regex.Matches(game.Assets.LoadStringSafe(id), @"\{[^}]*\}").Select(x => x.Value));
        Assert.Equal("{CNTR}{INK 006}", Codes(sign));
        Assert.Equal("{FAT }{NORS}{INK 001}", Codes(threat));

        string Fat() => string.Concat(game.Exchange.Resolve<ITextFormatter>().Format(threat).GetBlocks().Where(x => x.Style == TextStyle.Fat).Select(x => x.Text));
        Assert.Equal("killed", Fat()); // Neither a name nor the rest of the text

        game.Do("set User.Debug.OriginalFaults true"); // That is for the rules only
        Assert.Equal("{CNTR}{INK 006}", Codes(sign));
        Assert.Equal("killed", Fat());
        game.Do("set User.Debug.OriginalFaults false");
    }

    /// <summary>The window of a thing and the character screen call a class by the same text. In English two of them are the same word, in other languages they aren't</summary>
    [GameDataFact]
    public void ClassNamesTest()
    {
        BuildMod();
        Write("system.json", new Dictionary<int, string> { [97] = "Válečník", [98] = "Magička", [100] = "Osvícená", [104] = "Válečnice" });
        var game = new HeadlessGame();
        game.Exchange.Raise(new SetLanguageEvent(Czech), null);
        foreach (var (who, expected) in new[] { (Base.PartySheet.Drirr, "Válečník"), (Base.PartySheet.Siobhan, "Válečnice"), (Base.PartySheet.Sira, "Magička"), (Base.PartySheet.Harriet, "Osvícená") })
        {
            var sheet = game.Assets.LoadSheet(who);
            Assert.Equal(expected, game.Assets.LoadStringSafe(Game.Describe.DescribePlayerClass(sheet.PlayerClass)));
            var line = string.Concat(game.Exchange.Resolve<ITextFormatter>().Format("{SUBJ}{CLAS}", [(Token.Subject, sheet)]).GetBlocks().Select(x => x.Text));
            Assert.Equal(expected, line);
        }

        // Nobody else who can join has a class with the name of a woman
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.PartySheet))
            if (game.Assets.LoadSheet(id) is { } sheet && sheet.PlayerClass is PlayerClass.DjiKasMage or PlayerClass.EnlightenedOne or PlayerClass.Warrior)
                Assert.Equal((id, Gender.Female), (id, sheet.Gender));
    }

    /// <summary>A page of a conversation ends between two lines, also after empty ones, and nothing is left out between two pages</summary>
    [GameDataFact]
    public void PagesOfLongTalksTest()
    {
        var game = new HeadlessGame();
        var formatter = game.Exchange.Resolve<ITextFormatter>();
        int longOnes = 0, withEmptyLines = 0;
        foreach (var set in AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventText))
        {
            int count = game.Assets.LoadStringSet(new StringSetId(set.Type, set.Id), null)?.Count ?? 0;
            for (int i = 0; i < count; i++)
            {
                var id = new StringId(new StringSetId(set.Type, set.Id), (ushort)i);
                if (game.Assets.LoadStringSafe(id).Length < 400)
                    continue;

                var window = new ConversationTextWindow(1);
                game.Exchange.Attach(window);
                window.Show(formatter.Format(id), null);
                window.Render(new Rectangle(0, 0, 360, 192), 0, null);
                var ui = ConversationPlayer.Descendants(window).OfType<UiText>().Single();
                if (ui.MaxScrollOffset > 0)
                {
                    longOnes++;
                    var heights = ConversationPlayer.Descendants(ui).OfType<UiTextLine>().Select(x => x.Height).ToList();
                    if (ConversationPlayer.Descendants(ui).OfType<UiTextLine>().Any(x => x.Width == 0))
                        withEmptyLines++;

                    var edges = new HashSet<int> { 0 };
                    foreach (var height in heights)
                        edges.Add(edges.Max() + height);

                    for (int page = 0; page <= ui.MaxScrollOffset; page = page == ui.MaxScrollOffset ? int.MaxValue : Math.Min(ui.MaxScrollOffset, page + ui.PageSize))
                    {
                        Assert.True(edges.Contains(page), $"{id}: the page at {page} begins in the middle of a line");
                        Assert.True(edges.Contains(page + ui.PageSize), $"{id}: the page at {page} ends in the middle of a line");
                    }
                }

                window.Remove();
            }
        }

        Assert.True(longOnes > 5 && withEmptyLines > 1, $"{longOnes} texts with more than a page, {withEmptyLines} of them with empty lines");
    }

    /// <summary>A change of the colour or of the style doesn't glue two words together. The original writes the space before the code, after it or both</summary>
    [GameDataTheory]
    [InlineData("It says: {INK 006} City Park Hotel.", "It says: City Park Hotel.")]
    [InlineData("you are {FAT } alive {NORS}, all", "you are alive, all")]
    [InlineData("one {INK 006}two", "one two")]
    [InlineData("one{INK 006} two", "one two")]
    [InlineData("one{INK 006}two", "onetwo")]
    [InlineData("one{INK 006} {FAT }two", "one two")]
    [InlineData("{INK 006} one ^ {INK 001} two", "one|two")]
    public void SpaceBetweenColoursTest(string text, string expected)
    {
        var game = new HeadlessGame();
        var ui = new UiText(game.Exchange.Resolve<ITextFormatter>().Format(text));
        game.Exchange.Attach(ui);
        ui.Render(new Rectangle(0, 0, 300, 50), 0, null);
        Assert.Equal(expected, string.Join("|", Texts(ui)));
        ui.Remove();
    }

    /// <summary>Every colour that a text of the game asks for exists. One sign in Jirinaar has 66 by mistake</summary>
    [GameDataFact]
    public void InksOfTheTextsTest()
    {
        var assets = Load(null).Resolve<IAssetManager>();
        var inks = UAlbion.Tools.Translation.LoadedTexts.Load(assets).Values
            .SelectMany(x => System.Text.RegularExpressions.Regex.Matches(x ?? "", @"\{INK ?(\d+)\}"))
            .Select(x => int.Parse(x.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
            .Distinct()
            .Order()
            .ToList();

        Assert.Equal([1, 2, 3, 6], inks);
        foreach (var ink in inks)
            Assert.NotNull(assets.LoadFont(Base.Font.Regular, new InkId(AssetType.Ink, ink)));
    }

    /// <summary>The list of words has one entry for each word of the translation, whatever the original does</summary>
    [GameDataFact]
    public void OneEntryForOneWordTest()
    {
        BuildMod();
        Write("words3.json", new Dictionary<int, string> { [1185] = "jeskyně", [1186] = "jeskyně" });
        var game = new HeadlessGame();
        List<string> Entries(string language, params (int Word, WordStatus Status)[] known)
        {
            game.Exchange.Raise(new SetLanguageEvent(language), null);
            var window = new ConversationTopicWindow(1);
            game.Exchange.Attach(window);
            _ = window.GetWords(known.ToDictionary(x => Word(x.Word), x => x.Status));
            window.GetSize();
            var result = Texts(window);
            window.Remove();
            return result;
        }

        var entries = Entries(Czech, (1185, WordStatus.Discussed), (1186, WordStatus.Mentioned));
        Assert.Single(entries, x => x == "jeskyně");
        Assert.Equal(3, Entries("ENGLISH", (1185, WordStatus.Discussed), (1186, WordStatus.Mentioned)).Count); // And the entry to type one
        Assert.Equal(2, entries.Count);
    }

    /// <summary>A long talk brings more words than fit on the screen: the rest can be scrolled to, and the way to type one is always there</summary>
    [GameDataFact]
    public void ManyWordsTest()
    {
        var game = new HeadlessGame();
        var known = Enumerable.Range(500, 40).ToDictionary(Word, x => x < 510 ? WordStatus.Mentioned : WordStatus.Discussed);
        var window = new ConversationTopicWindow(1);
        game.Exchange.Attach(window);
        var chosen = window.GetWords(known);
        void Render() => window.Render(new Rectangle(0, 0, 360, 192), 0, null);
        Assert.InRange(window.GetSize().Y, 100, 192); // Above the status bar
        Render();
        var before = Texts(window);
        Assert.Equal(11 + 3, before.Count); // With the buttons to scroll and to type
        var typeIt = game.Assets.LoadStringSafe(Base.SystemText.MsgBox_EnterWord);
        Assert.Contains(typeIt, before);

        var all = new HashSet<string>(before);
        for (int i = 0; i < 60; i++)
        {
            game.Exchange.Raise(new UiScrollEvent(-1), null);
            Render();
            all.UnionWith(Texts(window));
        }

        var after = Texts(window);
        Assert.Contains(typeIt, after);
        Assert.Equal(11 + 3, after.Count);
        Assert.NotEqual(before, after);
        Assert.Superset(known.Keys.Select(x => game.Assets.LoadStringSafe(x)).ToHashSet(), all);

        game.Exchange.Raise(new RespondEvent(40), null); // The last one can be chosen as well
        Assert.True(chosen.IsCompleted);
        window.Remove();
    }

    /// <summary>A file that can't be read costs its texts, nothing else. Above all the options stay open</summary>
    [GameDataTheory]
    [InlineData("{ \"702\": \"aa")]
    [InlineData("null")]
    [InlineData("[ 1 ]")]
    [InlineData("")]
    public void DamagedFilesTest(string content)
    {
        var plain = Load(null).Resolve<IAssetManager>();
        var english = (plain.LoadStringSafe(Base.SystemText.MainMenu_NewGame), plain.LoadStringSafe(Word(529)), plain.LoadCharacterName(plain.LoadSheet(Base.PartySheet.Tom)),
            plain.LoadStringSafe(new StringId(new StringSetId(AssetType.MapText, 300), 2)));
        BuildMod();
        foreach (var file in new[] { "system.json", "ualbion.json", "items.json", "words2.json", "word_forms.json", "names.json", "MapText/300.json" })
        {
            Write(file, "");
            File.WriteAllText(Path.Combine(_folder, "Texts", file), content);
        }

        Assert.DoesNotContain(Czech, Offered(Load(null)));
        var assets = Load().Resolve<IAssetManager>();
        Assert.Equal(english, (assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame), assets.LoadStringSafe(Word(529)), assets.LoadCharacterName(assets.LoadSheet(Base.PartySheet.Tom)),
            assets.LoadStringSafe(new StringId(new StringSetId(AssetType.MapText, 300), 2))));

        var game = new HeadlessGame();
        foreach (var language in new[] { "ENGLISH", Czech })
        {
            game.Exchange.Raise(new SetLanguageEvent(language), null);
            var menu = new OptionsMenu();
            game.Exchange.Attach(menu);
            menu.GetSize();
            Assert.Contains("OK", Texts(menu));
            menu.Remove();
        }
    }

    [GameDataFact]
    public void OneWrongNameTest()
    {
        BuildMod();
        Write("names.json", new Dictionary<string, string> { ["Nobody.7"] = "a", ["PartySheet.x"] = "b", ["PartySheet.1"] = "Tomáš", ["c"] = "c" });
        var assets = Load().Resolve<IAssetManager>();
        Assert.Equal("Tomáš", assets.LoadCharacterName(assets.LoadSheet(Base.PartySheet.Tom)));
        Assert.Contains(_log, x => x.Contains("Nobody.7", StringComparison.Ordinal));
    }

    /// <summary>A text that a language of the original doesn't have comes in English, and changes without a language are made only once</summary>
    [GameDataFact]
    public void LastResortTest()
    {
        var english = Load(null).Resolve<IAssetManager>().LoadStringSafe(Base.SystemText.MainMenu_NewGame);
        if (!Offered(Load(null)).Contains("GERMAN"))
            Assert.Equal(english, Load("GERMAN").Resolve<IAssetManager>().LoadStringSafe(Base.SystemText.MainMenu_NewGame));

        BuildMod();
        Write("system.json", new Dictionary<int, string> { [702] = "aa" });
        Write("always.json", new Dictionary<int, string> { [704] = "bb" });
        var path = Path.Combine(_folder, "assets.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"Texts/system.json\": { \"Language\": \"CZECH\" }", "\"Texts/system.json\": { \"Language\": \"CZECH\" }, \"Texts/always.json\": {}", StringComparison.Ordinal));
        var exchange = Load();
        _log.Clear();
        var assets = exchange.Resolve<IAssetManager>();
        Assert.Equal(("aa", "bb"), (assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame), assets.LoadStringSafe(Base.SystemText.MainMenu_LoadGame)));
        Assert.Equal(2, _log.Count(x => x.Contains("SystemStrings", StringComparison.Ordinal)));
    }

    /// <summary>What is typed stays in its box, one line with the end of it</summary>
    [GameDataFact]
    public void TypedTextStaysInItsBoxTest()
    {
        var game = new HeadlessGame();
        var box = new TextPromptDialog(1);
        game.Exchange.Attach(box);
        const string name = "servisní paluba a ještě mnohem delší název uložené hry";
        foreach (var length in new[] { 0, 9, 15, name.Length })
        {
            while (box.Value.Length < length)
                game.Exchange.Raise(new TextEntryCharEvent(new System.Text.Rune(name[box.Value.Length])), null);

            Measure();
            var line = Assert.Single(ConversationPlayer.Descendants(box).OfType<UiTextLine>());
            var shown = Assert.Single(Texts(box));
            Assert.EndsWith(shown, name[..length], StringComparison.Ordinal);
            Assert.Equal(length < 20, shown.Length == length);
            Assert.InRange(line.Width, 0, 153);
            Assert.Equal(name[..length], box.Value);
        }

        Assert.True(Texts(box)[0].Length > 25);
        for (int i = 0; i < name.Length - 9; i++)
            game.Exchange.Raise(new TextEntryBackspaceEvent(), null);
        Measure();
        Assert.Equal(["servisní "], Texts(box));

        void Measure()
        {
            foreach (var text in ConversationPlayer.Descendants(box).OfType<UiText>().ToList())
                text.GetSize();
        }
    }

    [GameDataFact]
    public void EveryStoryWordCanBeReachedTest()
    {
        // The worst translation: all words are spelled in another way, and pairs of them in the same way
        BuildMod();
        var assets = Load(null).Resolve<IAssetManager>();
        var original = Enumerable.Range(500, 717).Where(x => !IsMissing(assets.LoadStringSafe(Word(x)))).ToDictionary(x => x, x => assets.LoadStringSafe(Word(x)));
        static string Translate(int x) => $"řeč {x / 2}";
        Write("words2.json", original.Keys.Where(x => x < 1000).ToDictionary(x => x, Translate));
        Write("words3.json", original.Keys.Where(x => x >= 1000).ToDictionary(x => x, Translate));

        var exchange = Load();
        var words = exchange.Resolve<IWordLookup>();
        assets = exchange.Resolve<IAssetManager>();
        int count = 0;
        foreach (var set in AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet).Select(x => assets.LoadEventSet(x)).Where(x => x != null))
        {
            foreach (var word in set.Events.Select(x => x.Event).OfType<ActionEvent>().Where(x => x.ActionType == ActionType.Word).Select(x => (WordId)x.Argument))
            {
                if (!original.TryGetValue(word.Id, out var spelling))
                    continue;

                count++;
                Assert.Contains(word, Numbers(words, words.Parse(Translate(word.Id)))); // Typed
                Assert.Contains(word, Numbers(words, words.ParseMarker(spelling))); // Chosen from the list, after a text had the marker
            }
        }

        Assert.True(count > 1000, $"{count} words");
    }
}
