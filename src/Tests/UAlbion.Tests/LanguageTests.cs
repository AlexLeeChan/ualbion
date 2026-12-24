using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Game;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Text;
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

    [GameDataFact]
    public void ALanguageThatIsGoneTest()
    {
        var assets = Load("KLINGON").Resolve<IAssetManager>(); // The settings are those of the time when there was a mod for it
        Assert.DoesNotContain("MISSING", assets.LoadStringSafe(Base.SystemText.MainMenu_NewGame), StringComparison.Ordinal);
        Assert.NotEmpty(assets.LoadCharacterName(assets.LoadSheet(Base.PartySheet.Tom)));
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

    static bool IsMissing(string text) => string.IsNullOrWhiteSpace(text) || text.StartsWith('!');

    /// <summary>The spelling decides in the original what is one word. A translation can have less or more spellings, but it must not change what a word leads to.</summary>
    [GameDataFact]
    public void WordsAreFoundInEveryLanguageTest()
    {
        // 527, 639 and 1164 are one word in English. 1185 and 1186 are two, but could be the same in the translation
        BuildMod();
        Write("words2.json", new Dictionary<int, string> { [527] = "kouzla", [639] = "magie", [529] = "Jirinár", [612] = "ZÚMI", [562] = "děs" });
        Write("words3.json", new Dictionary<int, string> { [1164] = "magie", [1185] = "jeskyně", [1186] = "jeskyně" });
        Write("word_forms.json", new Dictionary<int, string> { [529] = "Jirináru|Jirinárem", [1185] = "jeskyni|jeskyní" });

        var exchange = Load("ENGLISH");
        var words = exchange.Resolve<IWordLookup>();
        var numbers = Enumerable.Range(500, 717).Select(Word).ToList();
        var english = numbers.Select(x => words.GetMergedIndex(x)).ToList();
        var markers = numbers.Select(x => exchange.Resolve<IAssetManager>().LoadStringSafe(x)).ToList();
        var meanings = markers.Select(x => IsMissing(x) ? WordId.None : words.ParseMarker(x)).ToList();
        Assert.Equal(numbers.Where((_, i) => !IsMissing(markers[i])), numbers.Where((x, i) => !IsMissing(markers[i]) && words.GetHomonyms(meanings[i]).Contains(x)));
        Assert.Equal([Word(1185)], words.GetHomonyms(Word(1185)));
        Assert.Equal(WordId.None, words.Parse("Jirináru"));
        Assert.True(words.Parse("jirinaar") != WordId.None);

        exchange.Raise(new SetLanguageEvent(Czech), null);
        Assert.Equal(english, numbers.Select(x => words.GetMergedIndex(x))); // Saved games have these numbers
        Assert.Equal(meanings, markers.Select(x => IsMissing(x) ? WordId.None : words.ParseMarker(x))); // The markers stay as they are

        Assert.Equal([Word(527), Word(639), Word(1164)], words.GetHomonyms(words.Parse("kouzla")));
        Assert.Equal([Word(527), Word(639), Word(1164)], words.GetHomonyms(words.Parse("MAGIE")));
        Assert.Equal([Word(1185), Word(1186)], words.GetHomonyms(words.ParseMarker(markers[1186 - 500])));
        foreach (var typed in new[] { "Jirinár", " JIRINÁR ", "jirinar", "Jirináru", "jirinarem", "Jirinaar" })
            Assert.Equal(Word(529), words.Parse(typed));
        Assert.Equal(Word(612), words.Parse("zúmi"));
        Assert.Equal(Word(1185), words.Parse("jeskyni"));
        Assert.Equal(WordId.None, words.Parse("des kytek"));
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
                Assert.Contains(word, words.GetHomonyms(words.Parse(Translate(word.Id)))); // Typed
                Assert.Contains(word, words.GetHomonyms(words.ParseMarker(spelling))); // Chosen from the list, after a text had the marker
            }
        }

        Assert.True(count > 1000, $"{count} words");
    }
}
