using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UAlbion.Game.Text;

namespace UAlbion.Tools.Translation;

public enum Severity
{
    /// <summary>Such a text would do harm, so it stays in the original language</summary>
    Error,
    Warning
}

public record Problem(string Key, Severity Severity, string Rule, string Message)
{
    public override string ToString() => $"{Severity.ToString().ToUpperInvariant()} {Rule} [{Key}] {Message}";
}

/// <param name="IsLetter">Whether the fonts have it</param>
/// <param name="Width">Width in points of the screen, which has 360</param>
/// <param name="Glossary">Terms of the original and what one of the translated words has to begin with. Several possibilities are separated by '|'</param>
public record CheckerSettings(Func<char, bool> IsLetter, Func<string, int> Width, IReadOnlyDictionary<string, string> Glossary);

/// <summary>What can be found in a translation without understanding it.</summary>
public partial class Checker(CheckerSettings settings)
{
    // Words that hardly ever are Czech
    static readonly HashSet<string> EnglishWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "you", "your", "is", "are", "was", "were", "this", "that", "with", "have", "has", "not", "for", "from", "what", "who", "of", "it", "he", "she", "they", "we", "will", "can", "but", "there"
    };

    // These can be left out: the language can say it in another way
    static readonly HashSet<Token> Optional = [Token.He, Token.Him, Token.His, Token.NewLine];

    [GeneratedRegex(@"[\p{L}\p{N}]+(['’-][\p{L}\p{N}]+)*")] private static partial Regex WordPattern();
    [GeneratedRegex(@"[„“]")] private static partial Regex QuotePattern();
    [GeneratedRegex(@" [.,;:!?…](?!\.)")] private static partial Regex SpaceBeforeMarkPattern();

    static string Describe((Token Token, object Argument) x) => x.Argument == null ? $"{{{x.Token}}}" : $"{{{x.Token} {x.Argument}}}";

    // Codes in the order in which they have to stay. A word belongs to its block, but not to a place in it
    static List<string> Codes(string text, bool blocksAndValuesOnly) => Tokeniser.Tokenise(text)
        .Where(x => x.Token is not (Token.Text or Token.Gender) && !Optional.Contains(x.Token))
        .Where(x => !blocksAndValuesOnly || x.Token is Token.Block or Token.Parameter)
        .Select(Describe)
        .ToList();

    static List<string> WordsByBlock(string text)
    {
        int block = -1;
        var result = new List<string>();
        foreach (var x in Tokeniser.Tokenise(text))
        {
            if (x.Token == Token.Block) block = (int)x.Argument;
            if (x.Token == Token.Word) result.Add($"{block}: {((string)x.Argument).Trim().ToUpperInvariant()}");
        }

        return result.Distinct().Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>The largest width that such a text can have, or null if it is broken into lines</summary>
    public static int? GetRoom(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var parts = key.Split('.');
        int number = int.TryParse(parts[^1], CultureInfo.InvariantCulture, out var x) ? x : 0;
        return parts[0] switch
        {
            "system" when number is 57 or 58 or 59 => 16,
            "system" when number is >= 649 and <= 660 => 22, // STR, INT...
            "system" when number is 60 or 61 or 64 or 683 or 687 => 44, // Buttons
            "system" when number is >= 23 and <= 44 or >= 609 and <= 620 or >= 84 and <= 86 => 75, // Kinds of things, conditions
            "system" when number is >= 633 and <= 646 => 62, // Attributes and skills, with a bar behind them
            "system" when number is >= 203 and <= 356 => 118, // Spells
            "system" when number is >= 1 and <= 21 or 54 or 55 or 56 or >= 70 and <= 74 or 130 or 131 or >= 696 and <= 709 or 723 => 110, // Menus
            "item" => 118,
            "word" => 150,
            "name" => 110,
            "ui" when number is 2 or 3 or 4 or 26 => null,
            "ui" => 150,
            _ => null
        };
    }

    public IEnumerable<Problem> Check(TranslationBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        var key = block.Keys[0];
        Problem Error(string rule, string message) => new(key, Severity.Error, rule, message);
        Problem Warn(string rule, string message) => new(key, Severity.Warning, rule, message);

        var (original, translation) = (block.Original, block.Translation);
        if (string.IsNullOrWhiteSpace(translation))
        {
            yield return Warn("missing", original.Length > 80 ? original[..77] + "..." : original);
            yield break;
        }

        // Control codes
        if (translation.Count(x => x == '{') != translation.Count(x => x == '}'))
            yield return Error("codes", "a bracket is missing");
        else if (Tokeniser.Tokenise(translation).Any(x => x.Token == Token.Text && ((string)x.Argument).IndexOfAny(['{', '}']) >= 0))
            yield return Error("codes", "a bracket is in the wrong place");
        else
        {
            var (expected, found) = (Codes(original, false), Codes(translation, false));
            var lost = Except(expected, found);
            var added = Except(found, expected);
            if (lost.Count > 0 || added.Count > 0)
                yield return Error("codes", $"missing: {string.Join(' ', lost)}, too many: {string.Join(' ', added)}");
            else if (!Codes(original, true).SequenceEqual(Codes(translation, true)))
                yield return Error("codes", "blocks and values have to stay in their order");
            else if (!WordsByBlock(original).SequenceEqual(WordsByBlock(translation)))
                yield return Error("keywords", "the words are not in the same blocks as in the original");

            if (CountUnknown(original) != CountUnknown(translation))
                yield return Error("codes", "a code that nobody knows");
        }

        var plain = GameTexts.Plain(translation);
        var letters = string.Concat(Tokeniser.Tokenise(translation).Select(x => x.Token is Token.Text or Token.Gender ? (string)x.Argument : ""));
        var strange = letters.Where(x => x != ' ' && x != '|' && !settings.IsLetter(x)).Distinct().ToList();
        if (strange.Count > 0)
            yield return Error("letters", $"the fonts don't have {string.Join(' ', strange.Select(x => $"'{x}' (U+{(int)x:X4})"))}");

        // Quotes: „...“ and inside of them ‚...‘
        if (plain.Contains('"', StringComparison.Ordinal) || plain.Contains('”', StringComparison.Ordinal))
            yield return Warn("quotes", "straight or English quotes instead of „...“");
        bool isOpen = false, isWrong = false;
        foreach (Match quote in QuotePattern().Matches(plain))
        {
            isWrong |= isOpen == (quote.Value == "„");
            isOpen = quote.Value == "„";
        }

        if (isWrong || isOpen && plain.Count(x => x == '„') == original.Count(x => x == '"') / 2)
            yield return Warn("quotes", "„ and “ don't belong together");

        var shown = key.StartsWith("word.", StringComparison.Ordinal) ? MainForm(plain) : plain;
        if (GetRoom(key) is { } room && settings.Width(shown) is var width && width > Math.Max(room, settings.Width(GameTexts.Plain(original))))
            yield return Warn("too long", $"{width} points, there is room for {room}: {shown}");

        // Spaces decide where codes and values touch the text
        // Those at the end of some originals have no purpose
        if (char.IsWhiteSpace(original[0]) != char.IsWhiteSpace(translation[0]) || !char.IsWhiteSpace(original[^1]) && char.IsWhiteSpace(translation[^1]))
            yield return Warn("spaces", "at the beginning or the end, unlike the original");
        if (!GameTexts.Plain(original).Contains("  ", StringComparison.Ordinal) && letters.Contains("  ", StringComparison.Ordinal))
            yield return Warn("spaces", "two in a row");
        if (SpaceBeforeMarkPattern().IsMatch(WithValues(translation)) && !SpaceBeforeMarkPattern().IsMatch(WithValues(original)))
            yield return Warn("spaces", "before a punctuation mark");

        // Forgotten words
        var words = WordPattern().Matches(plain).Select(x => x.Value).ToList();
        var originalPlain = GameTexts.Plain(original);
        if (plain.Trim() == originalPlain.Trim() && !IsName(key) && !block.Notes.Any(x => x.StartsWith("same", StringComparison.Ordinal)))
            yield return Warn("untranslated", plain.Trim());
        else if (words.Where(EnglishWords.Contains).ToList() is { Count: > 0 } english)
            yield return Warn("untranslated", $"English words: {string.Join(", ", english.Distinct())}");

        foreach (var (term, allowed) in settings.Glossary)
            if (Regex.IsMatch(originalPlain, $@"\b{Regex.Escape(term)}\b", RegexOptions.IgnoreCase) && !allowed.Split('|').Any(x => plain.Contains(x, StringComparison.OrdinalIgnoreCase)))
                yield return Warn("glossary", $"{term} = {allowed}");
    }

    // Something is there in the place of a name or a number
    static string WithValues(string text) => string.Concat(Tokeniser.Tokenise(text).Select(x => x.Token switch
    {
        Token.Text => (string)x.Argument,
        Token.Name or Token.Parameter or Token.Damage or Token.Price or Token.Weapon or Token.Race or Token.Class or Token.Gender => "x",
        _ => ""
    }));

    static bool IsName(string key) => key.StartsWith("name.", StringComparison.Ordinal) || key.StartsWith("word.", StringComparison.Ordinal);

    // The tokeniser skips codes that it doesn't know. The original has some of them
    static int CountUnknown(string text) => text.Count(x => x == '{') - Tokeniser.Tokenise(text).Count(x => x.Token is not (Token.Text or Token.NewLine or Token.Parameter));

    static List<string> Except(IEnumerable<string> a, IEnumerable<string> b)
    {
        var result = a.ToList();
        foreach (var x in b)
            result.Remove(x);
        return result;
    }

    /// <summary>Words of conversations with the same translation are one word from then on: whoever asks gets the first answer that somebody has</summary>
    public static IEnumerable<Problem> CheckWords(IEnumerable<TranslationBlock> blocks, IReadOnlySet<int> wordsWithAnswer)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(wordsWithAnswer);
        var words = blocks.Where(x => x.Keys[0].StartsWith("word.", StringComparison.Ordinal)).ToList();
        foreach (var group in words.Where(x => !string.IsNullOrWhiteSpace(x.Translation)).GroupBy(x => MainForm(x.Translation).ToUpperInvariant()).Where(x => x.Count() > 1))
        {
            var answered = group.Count(x => x.Keys.Any(y => wordsWithAnswer.Contains(int.Parse(y.Split('.')[1], CultureInfo.InvariantCulture))));
            yield return new Problem(group.First().Keys[0], Severity.Warning, "keywords",
                $"\"{MainForm(group.First().Translation)}\" stands for {string.Join(" and ", group.Select(x => $"\"{x.Original}\""))}{(answered > 1 ? $", {answered} of them have answers" : "")}");
        }

        // Whoever types a form of one word must not get another one. The main forms win, also over those without accents
        static string Typed(string form) => UAlbion.Game.Text.WordLookup.WithoutAccents(form.Trim().ToUpperInvariant());
        var owners = new Dictionary<string, TranslationBlock>();
        foreach (var block in words.Where(x => !string.IsNullOrWhiteSpace(x.Translation)))
            owners.TryAdd(Typed(MainForm(block.Translation)), block);
        foreach (var block in words)
        {
            foreach (var form in block.Translation.Split('|').Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                if (owners.TryAdd(Typed(form), block) || owners[Typed(form)] is not { } other || other == block)
                    continue;
                if (!string.Equals(MainForm(other.Translation), MainForm(block.Translation), StringComparison.OrdinalIgnoreCase))
                    yield return new Problem(block.Keys[0], Severity.Warning, "keywords", $"\"{form.Trim()}\" is also a form of \"{MainForm(other.Translation)}\"");
            }
        }

        foreach (var block in words)
            if (block.Translation.Split('|').Any(x => string.IsNullOrWhiteSpace(x)) && block.Translation.Length > 0)
                yield return new Problem(block.Keys[0], Severity.Error, "keywords", "an empty form");
    }

    /// <summary>A word can have more forms, for the players who type it as it was in the sentence: "Jirinaar|Jirinaaru"</summary>
    public static string MainForm(string translation) => (translation ?? "").Split('|')[0].Trim();
}
