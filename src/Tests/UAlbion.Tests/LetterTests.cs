using System;
using System.IO;
using System.Linq;
using UAlbion.Api.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Letters that the original doesn't have</summary>
[Collection(GameDataCollection.Name)]
public class LetterTests
{
    const string CzechLetters = "áčďéěíňóřšťúůýž";
    const string Marks = "„“‚‘–…";

    static string Picture(MetaFont font, char c)
    {
        var buffer = font.GetRegionBuffer(c);
        var rows = new string[buffer.Height];
        for (int y = 0; y < rows.Length; y++)
            rows[y] = string.Concat(buffer.GetRow(y).ToArray().Select(x => x == 0 ? '.' : '#'));
        return string.Join('\n', rows);
    }

    static bool IsEmpty(string row) => row.All(x => x == '.');

    [GameDataTheory]
    [InlineData(Base.Font.Regular)]
    [InlineData(Base.Font.Bold)]
    public void CzechAlphabetTest(Base.Font id)
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var font = assets.LoadFont(id, Base.Ink.White);
        var plain = Enumerable.Range('a', 26).Select(x => (char)x).ToArray();
        var all = plain.Concat(CzechLetters).ToArray();
        all = [.. all, .. all.Select(char.ToUpperInvariant), .. Marks];

        Assert.Empty(all.Where(x => !font.SupportsCharacter(x)));
        var pictures = all.ToDictionary(x => x, x => Picture(font, x));
        Assert.Equal(all.Length, pictures.Values.Distinct().Count()); // Nobody takes one for another one

        foreach (var c in CzechLetters.Concat(CzechLetters.ToUpperInvariant()))
        {
            // They stand on the same line as the letter without the accent, and don't stick out by more than one row
            var letter = c.ToString().Normalize(System.Text.NormalizationForm.FormD)[0];
            var (with, without) = (pictures[c].Split('\n'), pictures[letter].Split('\n'));
            Assert.Equal(font.Definition.LineHeight + font.Definition.GetTop(c), with.Length);
            Assert.InRange(font.Definition.GetTop(c), 0, 1);
            Assert.Equal(without.Reverse().TakeWhile(IsEmpty).Count(), with.Reverse().TakeWhile(IsEmpty).Count());
            Assert.Equal(font.GetAdvance(c, ' '), with[0].Length + font.Definition.Margin);
        }
    }

    [Fact]
    public void DrawnGlyphTest()
    {
        var letter = new ReadOnlyImageBuffer<byte>(2, 3, 2, new byte[] { 1, 1, 2, 2, 3, 3 });
        var glyph = new DrawnGlyph { Base = 'x', Drop = [1], Rows = ["..5", ""], Top = 1 };
        Assert.Equal([0, 0, 5, 0, 0, 0, 1, 1, 0, 3, 3, 0], glyph.Draw(letter, 3, out var width));
        Assert.Equal(3, width);

        Assert.Equal([4, 0], new DrawnGlyph { Rows = ["4", "."] }.Draw(default, 2, out _));
        Assert.Throws<FormatException>(() => new DrawnGlyph { Rows = ["4", "."] }.Draw(default, 3, out _));
    }

    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("Tür ß é", "Tür ß é")]
    [InlineData("Před bouří", "Pred bourí")] // The original has the í
    [InlineData("ŽLUŤOUČKÝ kůň", "ZLUTOUCKÝ kun")]
    [InlineData("", "")]
    public void NamesOfSavedGamesTest(string name, string inTheOriginal)
    {
        var bytes = SavedGameName.ToBytes(name);
        Assert.Equal(name, SavedGameName.FromBytes(bytes));
        Assert.Equal(inTheOriginal, FormatUtil.BytesTo850String(bytes.TakeWhile(x => x != 0).ToArray()));
        Assert.Equal(name == inTheOriginal, !bytes.Contains((byte)0)); // As before
    }

    [Fact]
    public void ForeignNamesOfSavedGamesTest()
    {
        Assert.Equal("abc", SavedGameName.FromBytes([(byte)'a', (byte)'b', (byte)'c', 0, 0]));
        Assert.Equal("abc", SavedGameName.FromBytes([(byte)'a', (byte)'b', (byte)'c', 0, 200, 7]));
        Assert.Equal("abc", SavedGameName.FromBytes([(byte)'a', (byte)'b', (byte)'c', 0, (byte)'x', (byte)'y']));
    }

    [GameDataFact]
    public void SaveWithACzechNameTest()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var path = Path.GetTempFileName();
        try
        {
            var game = new HeadlessGame();
            game.Do(new Game.Events.NewGameEvent(Base.Map.TorontoBegin, 20, 20));
            var saved = (SavedGame)typeof(Game.State.GameState).GetField("_game", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(game.State);
            saved!.Name = "Říčka";
            using (var writer = AlbionSerdes.CreateWriter())
            {
                SavedGame.Serdes(saved, Config.AssetMapping.Global, writer, game.Exchange.Resolve<ISpellManager>());
                File.WriteAllBytes(path, writer.GetMemory().ToArray());
            }

            using (var reader = AlbionSerdes.CreateReader(File.OpenRead(path)))
                Assert.Equal("Říčka", SavedGame.GetName(reader));

            var loaded = game.Exchange.Resolve<IModApplier>().LoadSavedGame(path);
            Assert.Equal("Říčka", loaded.Name);
            Assert.Equal(saved.MapId, loaded.MapId);
        }
        finally { File.Delete(path); }
    }
}
