using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Parsers;
using UAlbion.Api;
using Xunit;

namespace UAlbion.Formats.Tests;

public class TextChangesTests
{
    static string Describe(TextChanges changes) => string.Join(" | ", changes.Changes.Select(x => $"{x.Old}>{x.New}{(x.Skipped > 0 ? $"#{x.Skipped}" : "")}"));

    [Theory]
    [InlineData("a cat and a dog", "a cat and a dog", "")]
    [InlineData("a cat and a dog", "a cat and a cow", "dog>cow")]
    [InlineData("a cat and a dog", "a cat and the dog", "a>the#3")] // Letters count too, those in "cat" and "and"
    [InlineData("a cat and a dog", "one cat and a dog", "a>one")]
    [InlineData("the the the", "the the a", "the>a#2")]
    [InlineData("left right", "left and right", " > and ")] // Something new holds on to its neighbour
    [InlineData("right", "the right", "right>the right")]
    [InlineData("right", "right.", "right>right.")]
    [InlineData("one two three four", "one three four", "two >")]
    [InlineData("one two three four", "1 2 three four", "one two>1 2")] // Only a space between them
    [InlineData("one, two", "one; two", ",>;")]
    [InlineData("{INK 001}one{INK 002} two", "{INK 001}one{INK 001} two", "{INK 002}>{INK 001}")]
    [InlineData("a ^ ^ b", "a ^ b", "^ >#1")]
    [InlineData("naïve café", "naïve bar", "café>bar")]
    public void AsFewWordsAsPossible(string original, string corrected, string expected)
    {
        var changes = TextChanges.Between(original, corrected);
        Assert.Equal(expected, Describe(changes));
        Assert.Equal(corrected, changes.Apply(original));
    }

    [Fact]
    public void AnyTextsLeadToEachOther()
    {
        var random = new Random(5);
        string Text() => string.Concat(Enumerable.Range(0, random.Next(1, 14)).Select(_ => new[] { "a", "b", "ab", " ", " ", ", ", ".", "{X}", "^" }[random.Next(9)]));
        for (int i = 0; i < 20000; i++)
        {
            var (from, to) = (Text(), Text());
            Assert.Equal(to, TextChanges.Between(from, to).Apply(from));
        }
    }

    [Fact]
    public void AnotherTextStaysAsItIs()
    {
        var changes = TextChanges.Between("a cat", "a dog");
        Assert.Null(changes.Apply("a cat."));
        Assert.Null(changes.Apply("A cat"));
        Assert.Null(changes.Apply(""));
        Assert.Null(changes.Apply(null));
    }

    /// <summary>Somebody has written the file by hand: what isn't there, stands before the last change, or is empty</summary>
    [Fact]
    public void WrongChangesDoNothing()
    {
        const string text = "one two two";
        string Apply(params TextChange[] x) => new TextChanges(TextChanges.CheckSumOf(text), x).Apply(text);
        Assert.Equal("one 2 3", Apply(new TextChange("two", "2"), new TextChange("two", "3", 1)));
        Assert.Null(Apply(new TextChange("three", "3")));
        Assert.Null(Apply(new TextChange("two", "3", 2)));
        Assert.Null(Apply(new TextChange("two", "3", 1), new TextChange("one", "1")));
        Assert.Null(Apply(new TextChange("two", "3"), new TextChange("two", "3")));
        Assert.Null(Apply(new TextChange("", "3")));
    }

    static TextPatch Load(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        using var s = AlbionSerdes.CreateReader(bytes);
        return (TextPatch)new TextPatchLoader().Serdes(null, s, new AssetLoadContext(default, null, new ModContext("Test", new FormatJsonUtil(), new MockFileSystem(false), new AssetMapping())));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WholeTextsAndChangesInOneFile(bool isList)
    {
        string[] texts = ["zero", "a cat and a cat", "two", "a cow"];
        IStringSet set = isList ? new ListStringSet(texts) : ToDictionary(texts);
        var patch = Load($$"""{ "0": "null", "1": ["{{TextChanges.CheckSumOf(texts[1])}}", ["cat", "dog", 1]], "3": ["00000000", ["cow", "pig"]], "9": ["00000000", ["cow", "pig"]] }""");
        var result = (IStringSet)patch.Apply(set, out var unfit);
        string Get(int number) => result.GetString(new StringId(Ids.StringSetId.None, (ushort)number));
        Assert.Equal(["null", "a cat and a dog", "two", "a cow", null], new[] { 0, 1, 2, 3, 9 }.Select(Get));
        Assert.Equal([3, 9], unfit);
        Assert.Equal(4, result.Count); // Nothing new
        Assert.Equal([2], patch.GetMissing(set));
        Assert.Equal("a cat and a cat", set.GetString(new StringId(Ids.StringSetId.None, 1))); // The original is shared
    }

    static IntStringDictionary ToDictionary(IEnumerable<string> texts)
    {
        var result = new IntStringDictionary();
        foreach (var text in texts) result[result.Count] = text;
        return result;
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[5]")]
    [InlineData("[\"12345678\", [\"a\"]]")]
    [InlineData("[\"12345678\", [\"a\", \"b\", \"c\"]]")]
    [InlineData("5")]
    public void ADamagedFileIsAnError(string text) => Assert.ThrowsAny<Exception>(() => Load($$"""{ "1": {{text}} }"""));
}
