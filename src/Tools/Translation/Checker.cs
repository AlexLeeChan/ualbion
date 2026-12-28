using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UAlbion.Game.Assets;
using UAlbion.Game.Text;

namespace UAlbion.Tools.Translation;

public enum Severity
{
    /// <summary>Such a text would do harm, so it stays in the original language</summary>
    Error,
    Warning,
    /// <summary>Good to know, nothing to repair</summary>
    Note
}

public record Problem(string Key, Severity Severity, string Rule, string Message)
{
    public override string ToString() => $"{Severity.ToString().ToUpperInvariant()} {Rule} [{Key}] {Message}";
}

/// <param name="IsLetter">Whether the fonts have it</param>
/// <param name="Width">Width in points of the screen, which has 360</param>
/// <param name="Glossary">Terms of the original and what one of the translated words has to begin with. Several possibilities are separated by '|'</param>
/// <param name="IsCorrection">The language stays the same, so what is only right for Czech doesn't matter</param>
public record CheckerSettings(Func<char, bool> IsLetter, Func<string, int> Width, IReadOnlyDictionary<string, string> Glossary, bool IsCorrection = false);

/// <summary>What can be found in a translation without understanding it.</summary>
public partial class Checker(CheckerSettings settings)
{
    // Words that hardly ever are Czech
    static readonly HashSet<string> EnglishWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "you", "your", "is", "are", "was", "were", "this", "that", "with", "have", "has", "not", "for", "from", "what", "who", "of", "it", "he", "she", "they", "we", "will", "can", "but", "there"
    };

    // These can be left out: the language can say it in another way
    static readonly HashSet<Token> Optional = [Token.He, Token.Him, Token.HimDative, Token.His, Token.NewLine];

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

    const int StatusBar = 177;

    /// <summary>The room for a text in points and lines. Null if there is as much as it needs</summary>
    /// <param name="key">The key of the text</param>
    /// <param name="context">Where it is shown</param>
    public static (int Width, int Lines)? GetRoom(string key, IEnumerable<string> context = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        var parts = key.Split('.');
        int number = int.TryParse(parts[^1], CultureInfo.InvariantCulture, out var x) ? x : 0;
        return parts[0] switch
        {
            "system" => GetSystemRoom((Base.SystemText)number),
            "item" => (118, 1),
            "word" => (150, 1),
            "name" => (110, 1),
            "ui" when number is 2 or 3 or 4 or 26 => (StatusBar, 3),
            "ui" => (150, 1),
            _ when context?.Any(x => x.StartsWith("QuickInfo", StringComparison.Ordinal)) == true => (StatusBar, 3),
            _ => null // Windows that grow or can be scrolled
        };
    }

    // Measured in the layouts of src/Game/Gui. The names of the texts tell the place
    static (int Width, int Lines)? GetSystemRoom(Base.SystemText id)
    {
        var name = id.ToString();
        bool Is(string prefix) => name.StartsWith(prefix, StringComparison.Ordinal);
        return id switch
        {
            Base.SystemText.Inv_I or Base.SystemText.Inv_II or Base.SystemText.Inv_III => (16, 1),
            >= Base.SystemText.Attrib_STR and <= Base.SystemText.Skill_LP => (22, 1), // In front of the bars
            Base.SystemText.Inv_WeightNKg => (65, 1),
            Base.SystemText.Inv1_LifePoints or Base.SystemText.Inv1_SpellPoints or Base.SystemText.Inv1_ExperiencePoints or Base.SystemText.Inv1_TrainingPoints => (79, 1),
            Base.SystemText.Inv1_NYearsOldRaceClassLevelN => (125, 4),
            Base.SystemText.Inv_Backpack or Base.SystemText.Shop_Merchant or Base.SystemText.Chest_Chest or Base.SystemText.Shop_GoldAll => (60, 1),
            Base.SystemText.MsgBox_Yes or Base.SystemText.MsgBox_No or Base.SystemText.MsgBox_OK or Base.SystemText.Examine1_More => (44, 1),
            Base.SystemText.MainMenu_PleaseEnterANameForThisSavedGame => (170, 1),
            Base.SystemText.MainMenu_WhichSavedGameDoYouWantToLoad or Base.SystemText.MainMenu_SaveOnWhichPosition or Base.SystemText.MainMenu_EmptyPosition => (240, 1),
            Base.SystemText.MainMenu_DoYouReallyWantToQuit or Base.SystemText.MainMenu_DoYouReallyWantToOverwriteThisSavedGame or Base.SystemText.MainMenu_DoYouReallyWantToStartANewGame => (231, 3),
            _ when number(id) is 417 or 734 or 748 or 749 or 761 => null, // Windows of their own
            _ when Is("Attrib_") || Is("Skill_") => (125, 1), // In the status bar with two numbers behind them
            _ when number(id) is >= 203 and <= 356 => (118, 1), // Spells in their list
            _ when Is("ItemType_") || Is("Class_") || Is("Race_") || Is("Lang_") || Is("Automap_") => (75, 1),
            _ when Is("Condition_") => name.Contains("_X", StringComparison.Ordinal) ? (StatusBar, 3) : (75, 1),
            _ when Is("Inv2_") || Is("Inv3_") || Is("SpellClass_") => (125, 1),
            _ when Is("Options_") => (156, 1),
            Base.SystemText.MainMenu_NoSavedGamesFound or Base.SystemText.MainMenu_NotEnoughRoomOnYourHardDrive => (StatusBar, 3),
            _ when Is("MainMenu_") || Is("InvPopup_") && !name.Contains("_X", StringComparison.Ordinal) && !name.Contains("Not", StringComparison.Ordinal) => (110, 1),
            Base.SystemText.PartyPopup_TalkTo or Base.SystemText.PartyPopup_MakeLeader or Base.SystemText.PartyPopup_UseMagic or Base.SystemText.PartyPopup_CharacterScreen => (110, 1),
            _ when Is("Examine") => (110, 1),
            // One line under the mouse
            _ when Is("SpellSelect_") || Is("Item_") || Is("Combat_Exit") || Is("Chest_Exit") || Is("Door_Exit") || Is("Shop_Exit") || Is("Misc_Exit") || Is("PartyPortrait_") || Is("PartyPopup_") || Is("Inv_") => (StatusBar, 1),
            _ when Is("Meta_") => (60, 1),
            _ when Is("Dialog_") => null,
            _ => (StatusBar, 3) // Messages in the status bar. The windows with questions are wider
        };

        static int number(Base.SystemText x) => (int)x;
    }

    // Values count as a short number, words are not broken
    int CountLines(string text, int width)
    {
        int lines = 1, used = 0;
        foreach (var token in Tokeniser.Tokenise(text))
        {
            if (token.Token == Token.NewLine) { lines++; used = 0; }
            var part = token.Token switch
            {
                Token.Text => (string)token.Argument,
                Token.Gender => ((string)token.Argument).Split('|').MaxBy(x => x.Length),
                Token.Parameter or Token.Damage or Token.Price => "00",
                Token.Name or Token.Weapon => "Mellthas",
                _ => ""
            };

            foreach (var word in part!.Split(' ').SelectMany((x, i) => i == 0 ? new[] { x } : [" ", x]).Where(x => x.Length > 0))
            {
                int size = settings.Width(word);
                if (used + size > width && used > 0 && word != " ")
                {
                    lines += 1;
                    used = 0;
                }

                used += size;
                if (used > width && used == size) // A single word that is too long
                    return int.MaxValue;
            }
        }

        return lines;
    }

    // Who is meant where a name or an ending comes: the last person named before it
    static (List<string> Named, bool HasEndingWithoutPerson, List<string> Endings) GetPeople(string text)
    {
        string who = null;
        bool isLost = false;
        var named = new List<string>();
        var endings = new List<string>();
        foreach (var x in Tokeniser.Tokenise(text))
        {
            if (x.Token is Token.Combatant or Token.Inventory or Token.Leader or Token.Subject or Token.Victim) who = x.Token.ToString();
            if (x.Token == Token.Name) named.Add(who ?? "nobody");
            if (x.Token != Token.Gender) continue;
            isLost |= who == null;
            endings.Add((string)x.Argument);
        }

        return (named, isLost, endings);
    }

    public IEnumerable<Problem> Check(TranslationBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        var key = block.Keys[0];
        Problem Error(string rule, string message) => new(key, Severity.Error, rule, message);
        Problem Warn(string rule, string message) => new(key, Severity.Warning, rule, message);
        bool HasNote(string word) => block.Notes.Any(x => x.StartsWith(word, StringComparison.OrdinalIgnoreCase));

        // Where the original has a wrong code, a translation may have the right one or the same
        var (original, translation) = (OriginalTextFaults.Correct(key, block.Original), OriginalTextFaults.Correct(key, block.Translation));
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
            if ((lost.Count > 0 || added.Count > 0) && settings.IsCorrection && HasNote("codes"))
                yield return new Problem(key, Severity.Note, "codes", $"no longer: {string.Join(' ', lost)}, new: {string.Join(' ', added)}");
            else if (lost.Count > 0 || added.Count > 0)
                yield return Error("codes", $"missing: {string.Join(' ', lost)}, too many: {string.Join(' ', added)}");
            else if (!Codes(original, true).SequenceEqual(Codes(translation, true)))
                yield return Error("codes", "blocks and values have to stay in their order");
            else if (!WordsByBlock(original).SequenceEqual(WordsByBlock(translation)))
                yield return Error("keywords", "the words are not in the same blocks as in the original");

            var (people, before) = (GetPeople(translation), GetPeople(original));
            if (people.Named.Contains("nobody") && !before.Named.Contains("nobody"))
                yield return Error("people", "{NAME} stands before the code that tells whose name it is");
            else if (!people.Named.SequenceEqual(before.Named) && people.Named.Order().SequenceEqual(before.Named.Order()) && !HasNote("order"))
                yield return Error("people", $"{string.Join(", ", before.Named)} became {string.Join(", ", people.Named)}: is it still clear who does it to whom? If so, add a note that begins with \"order\"");
            if (people.HasEndingWithoutPerson)
                yield return Error("gender", "{GEND} without a person before it always takes the first form. A value like %s is no person");
            if (people.Endings.Find(x => x.Split('|').Length != 3) is { } wrong)
                yield return Error("gender", $"{{GEND {wrong}}} needs three forms: man|woman|thing");
            if (!settings.IsCorrection && people.Named.Count > 0 && !HasNote("gender") && FindMasculine(translation) is { } verb)
                yield return Warn("gender", $"\"{verb}\" looks like a form for men only, although anybody can be meant: {{GEND ...}}, or a note that begins with \"gender\"");

            if (CountUnknown(original) != CountUnknown(translation))
                yield return Error("codes", "a code that nobody knows");
        }

        var plain = GameTexts.Plain(translation);
        var letters = string.Concat(Tokeniser.Tokenise(translation).Select(x => x.Token is Token.Text or Token.Gender ? (string)x.Argument : ""));
        var strange = letters.Where(x => x is not (' ' or '|' or Tokeniser.SoftHyphen) && !settings.IsLetter(x)).Distinct().ToList();
        if (strange.Count > 0)
            yield return Error("letters", $"the fonts don't have {string.Join(' ', strange.Select(x => $"'{x}' (U+{(int)x:X4})"))}");

        // Quotes: „...“ and inside of them ‚...‘
        if (!settings.IsCorrection && (plain.Contains('"', StringComparison.Ordinal) || plain.Contains('”', StringComparison.Ordinal)))
            yield return Warn("quotes", "straight or English quotes instead of „...“");
        bool isOpen = false, isWrong = false;
        foreach (Match quote in QuotePattern().Matches(plain))
        {
            isWrong |= isOpen == (quote.Value == "„");
            isOpen = quote.Value == "„";
        }

        if (isWrong || isOpen && plain.Count(x => x == '„') == original.Count(x => x == '"') / 2)
            yield return Warn("quotes", "„ and “ don't belong together");

        var shown = key.StartsWith("word.", StringComparison.Ordinal) ? MainForm(plain) : translation;
        if (GetRoom(key, block.Context) is { } room && CountLines(shown, room.Width) is var lines && lines > Math.Max(room.Lines, CountLines(original, room.Width)))
            yield return Warn("too long", $"{(lines == int.MaxValue ? "a word is wider" : $"{lines} lines")}, there is room for {room.Lines} with {room.Width} points: {plain}");

        // Spaces decide where codes and values touch the text
        // Those at the end of some originals have no purpose
        if (char.IsWhiteSpace(original[0]) != char.IsWhiteSpace(translation[0]) || !char.IsWhiteSpace(original[^1]) && char.IsWhiteSpace(translation[^1]))
            yield return Warn("spaces", "at the beginning or the end, unlike the original");
        if (!GameTexts.Plain(original).Contains("  ", StringComparison.Ordinal) && letters.Contains("  ", StringComparison.Ordinal))
            yield return Warn("spaces", "two in a row");
        if (SpaceBeforeMarkPattern().IsMatch(WithValues(translation)) && !SpaceBeforeMarkPattern().IsMatch(WithValues(original)))
            yield return Warn("spaces", "before a punctuation mark");

        if (settings.IsCorrection)
            yield break;

        // Forgotten words
        var words = WordPattern().Matches(plain).Select(x => x.Value).ToList();
        var originalPlain = GameTexts.Plain(original);
        if (plain.Trim() == originalPlain.Trim() && !IsName(key) && !HasNote("same"))
            yield return Warn("untranslated", plain.Trim());
        else if (words.Where(EnglishWords.Contains).ToList() is { Count: > 0 } english)
            yield return Warn("untranslated", $"English words: {string.Join(", ", english.Distinct())}");

        foreach (var (term, allowed) in settings.Glossary)
            if (Regex.IsMatch(originalPlain, $@"\b{Regex.Escape(term)}\b", RegexOptions.IgnoreCase) && !allowed.Split('|').Any(x => plain.Contains(x, StringComparison.OrdinalIgnoreCase)))
                yield return Warn("glossary", $"{term} = {allowed}");
    }

    [GeneratedRegex(@"(?<![\p{L}|])(\p{L}{2,}l( (jsem|jsi|se|si))?(?!\p{L})|(?<=\b(je|není|byl) )\p{L}{3,}(ý|án|en)(?!\p{L}))")] private static partial Regex MasculinePattern();
    static readonly HashSet<string> NoVerbs = new(StringComparer.OrdinalIgnoreCase) { "cíl", "díl", "úkol", "stůl", "půl", "důl", "král", "sil", "kouzel", "hotel", "popel", "uhel", "úhel", "zel", "cel", "styl", "rozdíl", "podíl", "jil", "jen", "den" };

    // After the first name. Endings that depend on the gender are not in there
    static string FindMasculine(string text)
    {
        bool isNamed = false;
        foreach (var x in Tokeniser.Tokenise(text))
        {
            isNamed |= x.Token == Token.Name;
            if (!isNamed || x.Token != Token.Text)
                continue;

            if (MasculinePattern().Matches((string)x.Argument).Select(y => y.Value).FirstOrDefault(y => !NoVerbs.Contains(y.Split(' ')[0])) is { } found)
                return found;
        }

        return null;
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

    /// <summary>
    /// Words of conversations. If several of them get the same translation, the game gives all the answers one after the other. The translator
    /// should know it, above all if one person has an answer to each.
    /// </summary>
    /// <param name="blocks">All blocks</param>
    /// <param name="answers">Who has an answer to the number of a word</param>
    /// <param name="typedWords">Words that the player can only type</param>
    public static IEnumerable<Problem> CheckWords(IReadOnlyCollection<TranslationBlock> blocks, IReadOnlyDictionary<int, HashSet<string>> answers, IReadOnlySet<int> typedWords)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(typedWords);
        static IEnumerable<int> Numbers(TranslationBlock block) => block.Keys.Select(x => int.Parse(x.Split('.')[1], CultureInfo.InvariantCulture));
        var words = blocks.Where(x => x.Keys[0].StartsWith("word.", StringComparison.Ordinal)).ToList();
        foreach (var group in words.Where(x => !string.IsNullOrWhiteSpace(x.Translation)).GroupBy(x => MainForm(x.Translation).ToUpperInvariant()).Where(x => x.Count() > 1))
        {
            var both = group
                .SelectMany(x => Numbers(x).SelectMany(y => answers.GetValueOrDefault(y) ?? []).Distinct())
                .GroupBy(x => x)
                .Where(x => x.Count() > 1)
                .Select(x => x.Key)
                .Order(StringComparer.Ordinal)
                .ToList();
            yield return new Problem(group.First().Keys[0], Severity.Warning, "keywords",
                $"\"{MainForm(group.First().Translation)}\" stands for {string.Join(" and ", group.Select(x => $"\"{x.Original}\" [{x.Keys[0]}]"))}. {(both.Count == 0
                    ? "Nobody has an answer to both"
                    : $"Both answers come one after the other from {string.Join(", ", both.Take(8))}{(both.Count > 8 ? $" and {both.Count - 8} more" : "")}")}");
        }

        // What can only be typed has to be found in what people say
        var texts = blocks.Where(x => x.Keys[0].Split('.')[0] is "talk" or "map" && !string.IsNullOrWhiteSpace(x.Translation)).ToList();
        foreach (var block in words.Where(x => Numbers(x).Any(typedWords.Contains)))
        {
            if (string.IsNullOrWhiteSpace(block.Translation))
            {
                yield return new Problem(block.Keys[0], Severity.Warning, "only typed", $"\"{block.Original}\" is on no list and not translated: only the English word is understood");
                continue;
            }

            var forms = block.Translation.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            yield return new Problem(block.Keys[0], Severity.Note, "only typed", $"\"{block.Original}\" is on no list. Understood: {string.Join(", ", forms)}, all without accents too, and \"{block.Original}\"");
            foreach (var text in texts.Where(x => GameTexts.Contains(x.Original, block.Original) && !forms.Exists(y => GameTexts.Contains(x.Translation, y))))
                yield return new Problem(text.Keys[0], Severity.Warning, "only typed", $"the original says \"{block.Original}\", which can only be typed. None of the forms of [{block.Keys[0]}] is in the translation: {string.Join(", ", forms)}");
        }

        // Whoever types a form of two words gets the answer of the one that the partner knows (WordLookup.ParseAll)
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
                    yield return new Problem(block.Keys[0], Severity.Note, "keywords", $"\"{form.Trim()}\" is also a form of \"{MainForm(other.Translation)}\"");
            }
        }

        foreach (var block in words)
            if (block.Translation.Split('|').Any(x => string.IsNullOrWhiteSpace(x)) && block.Translation.Length > 0)
                yield return new Problem(block.Keys[0], Severity.Error, "keywords", "an empty form");
    }

    static string[] Forms(TranslationBlock word) => word.Translation.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
    static string Fold(string text) => UAlbion.Game.Text.WordLookup.WithoutAccents(text.Trim().ToUpperInvariant());

    // "fruit" and "fruits", "city" and "cities"
    static bool IsPluralOf(string many, string one) => string.Equals(many, one + "s", StringComparison.OrdinalIgnoreCase) || one.EndsWith('s') && string.Equals(many, one + "es", StringComparison.OrdinalIgnoreCase)
        || one.EndsWith('y') && string.Equals(many, one[..^1] + "ies", StringComparison.OrdinalIgnoreCase);
    static bool IsSameThing(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || IsPluralOf(a, b) || IsPluralOf(b, a);

    /// <summary>
    /// What a player reads on a thing or hears in a sentence is what he types. The person whom he asks must understand it, even if the translation has two words where the
    /// original has one, or the original two where the translation has one: a player read "ovoce" on the things and nobody could tell that a "plod" was for sale.
    /// </summary>
    /// <param name="blocks">All blocks</param>
    /// <param name="answers">Who has an answer to the number of a word</param>
    public static IEnumerable<Problem> CheckWhatIsRead(IReadOnlyCollection<TranslationBlock> blocks, IReadOnlyDictionary<int, HashSet<string>> answers)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(answers);
        var words = blocks
            .Where(x => x.Keys[0].StartsWith("word.", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(x.Translation))
            .Select(x => (Block: x, Key: x.Keys[0], x.Original, Forms: Forms(x), Folded: Forms(x).Select(Fold).ToHashSet(),
                People: x.Keys.SelectMany(y => answers.GetValueOrDefault(int.Parse(y.Split('.')[1], CultureInfo.InvariantCulture)) ?? []).ToHashSet()))
            .Where(x => x.People.Count > 0)
            .ToList();

        // Two words of the original that differ in their number only, and somebody knows one of them
        foreach (var one in words)
            foreach (var many in words.Where(x => IsPluralOf(x.Original.Trim(), one.Original.Trim())))
                foreach (var (known, other) in new[] { (one, many), (many, one) })
                    if (known.People.Except(other.People).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } people && other.Forms.Where(x => !known.Folded.Contains(Fold(x))).ToList() is { Count: > 0 } missing)
                        yield return new Problem(known.Key, Severity.Warning, "read as another", $"\"{known.Original}\" lacks {string.Join(", ", missing)}, the forms of \"{other.Original}\" [{other.Key}]. Only known as \"{known.Forms[0]}\" by {Few(people)}");

        // The name of a thing
        foreach (var item in blocks.Where(x => x.Keys[0].StartsWith("item.", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(x.Translation)))
            foreach (var word in words.Where(x => IsSameThing(x.Original.Trim(), item.Original.Trim()) && !x.Folded.Contains(Fold(item.Translation))))
                yield return new Problem(word.Key, Severity.Warning, "read as another", $"the thing \"{item.Original}\" [{string.Join(' ', item.Keys)}] is called {item.Translation.Trim()}, which is no form of \"{word.Original}\" = {string.Join(", ", word.Forms)}. Known by {Few(word.People)}");

        // A sentence of somebody who knows the word
        foreach (var text in blocks.Where(x => x.Keys[0].StartsWith("talk.", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(x.Translation) && x.Context.Count > 0))
        {
            var speakers = text.Context[0].Split(", ").Select(x => x.Split(" (")[0]).ToHashSet();
            foreach (var word in words.Where(x => x.People.Overlaps(speakers) && GameTexts.Contains(text.Original, x.Original) && !HasStemOf(text.Translation, x.Forms)))
            {
                var instead = words.Where(x => x.Key != word.Key && !GameTexts.Contains(text.Original, x.Original) && x.Forms.Any(y => GameTexts.Contains(text.Translation, y))).Select(x => $"\"{x.Forms[0]}\" [{x.Key}]").Take(3).ToList();
                yield return new Problem(word.Key, Severity.Note, "read as another", $"[{text.Keys[0]}] says \"{word.Original}\" but none of {string.Join(", ", word.Forms)}{(instead.Count > 0 ? $". Instead of it perhaps {string.Join(", ", instead)}" : "")}: {GameTexts.Plain(text.Translation).Trim()}");
            }
        }

        // Whoever reads another case of the word finds it by himself, or one of his friends does
        static bool HasStemOf(string text, string[] forms)
        {
            var stems = forms.SelectMany(x => WordPattern().Matches(x)).Select(x => Fold(x.Value)).Where(x => x.Length > 2).Select(x => x[..Math.Clamp(x.Length - 2, 3, 5)]).ToHashSet();
            return WordPattern().Matches(GameTexts.Plain(text)).Select(x => Fold(x.Value)).Any(x => stems.Any(y => x.StartsWith(y, StringComparison.Ordinal)));
        }

        static string Few(IReadOnlyCollection<string> people) => $"{string.Join(", ", people.Take(6))}{(people.Count > 6 ? $" and {people.Count - 6} more" : "")}";
    }

    /// <summary>A word can have more forms, for the players who type it as it was in the sentence: "Jirinaar|Jirinaaru"</summary>
    public static string MainForm(string translation) => (translation ?? "").Split('|')[0].Trim();
}
