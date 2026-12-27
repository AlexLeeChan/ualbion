using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UAlbion.Tools.Translation;

/// <summary>
/// Corrections of the English edition by the German one that it was translated from. A list with tabs: key, class, English, German, corrected
/// English, why. Below the first empty line are the texts that somebody has looked at and left.
/// A corrected word can have more forms to type, as in a translation: "shown|another one". The published one is always understood.
/// </summary>
public static class Corrections
{
    public static List<TranslationBlock> Parse(IEnumerable<string> lines, IReadOnlyDictionary<string, GameText> texts)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(texts);
        var result = new List<TranslationBlock>();
        foreach (var line in lines.Skip(1).TakeWhile(x => x.Length > 0))
        {
            var cells = line.Split('\t');
            if (cells.Length != 6)
                throw new FormatException($"Six columns expected: {line}");

            result.Add(new TranslationBlock
            {
                Keys = [cells[0]],
                Context = texts.TryGetValue(cells[0], out var text) ? [.. text.Context] : [],
                Original = cells[2],
                Translation = cells[4],
                Notes = [cells[5]]
            });
        }

        return result;
    }

    static int Number(string key) => int.Parse(key.Split('.')[1], CultureInfo.InvariantCulture);

    /// <summary>Whether each text is the one in the game, and whether everybody can tell the words apart that he has an answer to</summary>
    public static IEnumerable<Problem> Check(IReadOnlyCollection<TranslationBlock> blocks, IReadOnlyDictionary<string, GameText> texts, IReadOnlyDictionary<int, HashSet<string>> answers)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(answers);
        foreach (var block in blocks)
            if (!texts.TryGetValue(block.Keys[0], out var text) || text.Original != block.Original)
                yield return new Problem(block.Keys[0], Severity.Error, "original", "is another text in the game, or none");

        var corrected = blocks.Where(x => x.Keys[0].StartsWith("word.", StringComparison.Ordinal)).ToDictionary(x => Number(x.Keys[0]), x => x.Translation);
        var words = texts.Values.Where(x => x.Key.StartsWith("word.", StringComparison.Ordinal)).ToDictionary(x => Number(x.Key), x => x.Original.Trim());
        var forms = words
            .SelectMany(x => corrected.GetValueOrDefault(x.Key, "").Split('|').Append(x.Value).Select(y => (Form: y.Trim().ToUpperInvariant(), Number: x.Key)))
            .Where(x => x.Form.Length > 0)
            .Distinct()
            .GroupBy(x => x.Form);

        foreach (var form in forms)
        {
            // Numbers with the same published spelling are one word
            var meanings = form.GroupBy(x => words[x.Number], StringComparer.OrdinalIgnoreCase).ToList();
            if (meanings.Count < 2)
                continue;

            var both = meanings
                .SelectMany(x => x.SelectMany(y => answers.GetValueOrDefault(y.Number) ?? []).Distinct())
                .GroupBy(x => x)
                .Where(x => x.Count() > 1)
                .Select(x => x.Key)
                .Order(StringComparer.Ordinal)
                .ToList();
            var number = form.Select(x => x.Number).First(corrected.ContainsKey);
            if (both.Count > 0)
                yield return new Problem($"word.{number}", Severity.Error, "one form", $"\"{form.Key}\" stands for {string.Join(" and ", meanings.Select(x => $"\"{x.Key}\""))}, and {string.Join(", ", both)} can answer each");
        }
    }
}
