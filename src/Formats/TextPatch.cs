using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.Assets;

namespace UAlbion.Formats;

/// <summary>
/// The translation of a set of texts, or its corrections. It is put on top of the set in the original language, whatever isn't translated stays as it is.
/// </summary>
/// <param name="translation">Whole texts by their numbers</param>
/// <param name="changes">Texts of which only the changed words are known</param>
public class TextPatch(IntStringDictionary translation, IReadOnlyDictionary<int, TextChanges> changes = null) : IPatch
{
    readonly IntStringDictionary _translation = translation ?? throw new ArgumentNullException(nameof(translation));

    /// <summary>With all texts of another set</summary>
    public static TextPatch FromSet(object asset) => new(ToDictionary(asset));

    static IntStringDictionary ToDictionary(object asset)
    {
        var result = new IntStringDictionary();
        foreach (var (number, text) in Enumerate(asset))
            result[number] = text;
        return result;
    }

    static IEnumerable<(int Number, string Text)> Enumerate(object asset) => asset switch
    {
        IntStringDictionary dictionary => dictionary.OrderBy(x => x.Key).Select(x => (x.Key, x.Value)),
        ListStringSet list => list.Select((x, i) => (i, x)),
        _ => []
    };

    /// <summary>Numbers of the texts that aren't translated. Empty ones and those without any letter don't matter</summary>
    public IReadOnlyList<int> GetMissing(object asset) =>
        Enumerate(asset)
            .Where(x => x.Text?.Any(char.IsLetter) == true && string.IsNullOrWhiteSpace(_translation.GetValueOrDefault(x.Number)) && changes?.ContainsKey(x.Number) != true)
            .Select(x => x.Number)
            .ToList();

    public object Apply(object asset) => Apply(asset, out _);

    /// <param name="asset">The set in the original language</param>
    /// <param name="unfit">Numbers of the texts that aren't those that somebody has corrected. They stay as they are</param>
    public object Apply(object asset, out IReadOnlyList<int> unfit)
    {
        IStringSet result = asset is ListStringSet list ? new ListStringSet((IList<string>)list) : ToDictionary(asset);
        foreach (var (number, text) in _translation)
            if (!string.IsNullOrWhiteSpace(text))
                result.SetString(new StringId(Ids.StringSetId.None, (ushort)number), text);

        var others = new List<int>();
        foreach (var (number, change) in (changes ?? new Dictionary<int, TextChanges>()).OrderBy(x => x.Key))
        {
            var id = new StringId(Ids.StringSetId.None, (ushort)number);
            if (change.Apply(number < result.Count || result is IntStringDictionary ? result.GetString(id) : null) is { } corrected)
                result.SetString(id, corrected);
            else
                others.Add(number);
        }

        unfit = others;
        return result;
    }

    /// <summary>1, 2, 3, 7 as "1-3, 7"</summary>
    public static string DescribeNumbers(IReadOnlyList<int> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        var parts = new List<string>();
        for (int i = 0; i < numbers.Count; i++)
        {
            int first = i;
            while (i + 1 < numbers.Count && numbers[i + 1] == numbers[i] + 1)
                i++;
            parts.Add(first == i ? $"{numbers[i]}" : $"{numbers[first]}-{numbers[i]}");
        }

        return string.Join(", ", parts);
    }
}
