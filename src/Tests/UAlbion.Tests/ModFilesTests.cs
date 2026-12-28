using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using UAlbion.Api;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Assets;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>What the repository has in the folder mods</summary>
[Collection(GameDataCollection.Name)]
public class ModFilesTests
{
    static readonly FileSystem Disk = new(Directory.GetCurrentDirectory());
    static readonly string Mods = Path.Combine(ConfigUtil.FindBasePath(Disk), "mods");
    static ModConfig Config(string mod) => ModConfig.Load(Path.Combine(Mods, mod, ModConfig.ModConfigFilename), Disk, new FormatJsonUtil());
    static string[] Texts(string mod) => Directory.GetFiles(Path.Combine(Mods, mod, "Texts"), "*.json", SearchOption.AllDirectories);

    /// <summary>Its name doesn't begin with HD_, so it has to say itself that F11 is for it</summary>
    [Fact]
    public void TheExampleForHdPicturesCanBeSwitchedTest()
    {
        Assert.False(ModInfo.HasHdPictures("HD", new ModConfig()));
        Assert.True(ModInfo.HasHdPictures("HD", Config("HD")));
    }

    /// <summary>The English mod has no text of the game as a whole, but for single words and a name</summary>
    [Fact]
    public void TheEnglishModHasOnlyChangesTest()
    {
        Assert.NotEmpty(Texts("English"));
        foreach (var file in Texts("English"))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            bool hasWords = Path.GetFileName(file) is "word_corrections.json" or "names.json";
            Assert.All(json.RootElement.EnumerateObject(), x => Assert.Equal(hasWords ? JsonValueKind.String : JsonValueKind.Array, x.Value.ValueKind));
        }
    }

    /// <summary>All of them are made for the texts of the English edition on the disc: a text that they don't fit would stay as it is</summary>
    [GameDataFact]
    public void AllChangesFitTest()
    {
        IAssetManager original, corrected;
        try
        {
            HeadlessGame.Mods = ["Albion"];
            original = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
            HeadlessGame.Mods = ["Albion", "English"];
            corrected = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        }
        finally { HeadlessGame.Mods = ["Albion"]; }

        int count = 0;
        foreach (var file in Texts("English"))
        {
            AssetType type = Path.GetFileName(Path.GetDirectoryName(file)) switch { "MapText" => AssetType.MapText, "EventText" => AssetType.EventText, _ => AssetType.None };
            if (type == AssetType.None)
                continue;

            var set = new StringSetId(type, int.Parse(Path.GetFileNameWithoutExtension(file), CultureInfo.InvariantCulture));
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var number in json.RootElement.EnumerateObject().Select(x => ushort.Parse(x.Name, CultureInfo.InvariantCulture)))
            {
                var id = new StringId(set, number);
                Assert.True(original.LoadStringRaw(id) != corrected.LoadStringRaw(id), $"{set}:{number}");
                count++;
            }
        }

        Assert.True(count > 1000);
    }

    /// <summary>Who starts the program for the first time reads the corrected English, and Czech is among the languages of the options</summary>
    [GameDataFact]
    public void BothAreSwitchedOnFromTheBeginningTest()
    {
        static string Read(params string[] mods)
        {
            HeadlessGame.Mods = mods;
            return HeadlessGame.LoadAssets().Resolve<IAssetManager>().LoadStringRaw(new StringId(new StringSetId(AssetType.MapText, 300), 25));
        }

        try
        {
            var published = Read("Albion");
            var corrected = Read("Albion", "English");
            Assert.NotEqual(published, corrected);

            HeadlessGame.Mods = null; // Those of the settings, as they are when nobody has changed them
            var exchange = HeadlessGame.LoadAssets();
            var assets = exchange.Resolve<IAssetManager>();
            Assert.Equal(corrected, assets.LoadStringRaw(new StringId(new StringSetId(AssetType.MapText, 300), 25)));
            Assert.Contains("CZECH", exchange.Resolve<IModApplier>().AvailableLanguages.Select(x => x.Id));

            exchange.Raise(new SetLanguageEvent("CZECH"), null);
            Assert.Equal("Hlavní nabídka", assets.LoadStringRaw((TextId)Base.SystemText.MainMenu_MainMenu));
        }
        finally { HeadlessGame.Mods = ["Albion"]; }
    }
}
