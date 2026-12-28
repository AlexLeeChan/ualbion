using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;

namespace UAlbion.Game.Text;

/// <summary>
/// The dictionary of the conversations. In a translation every word has two spellings: that of the original language is in the
/// markers of the texts and decides what belongs together, that of the current language is shown and typed.
/// The German and the French edition have markers of their own. Where the English one has the same word for two, they often have two
/// words, and the other way round. Saved games count the words of the English edition, whatever the language is.
/// A corrected word of an edition is shown and typed like that of a translation: markers and saved games go on using the published one.
/// </summary>
public class WordLookup : GameServiceComponent<IWordLookup>, IWordLookup
{
    readonly Dictionary<string, List<WordId>> _originals = []; // The spellings of the original language
    readonly Dictionary<string, List<WordId>> _lookup = []; // Those of the current one
    readonly Dictionary<string, List<(WordId Id, Closeness Closeness)>> _forms = []; // Other ways to type them, the best one first
    readonly Dictionary<WordId, string> _reverse = [];
    readonly Dictionary<WordId, string> _corrected = []; // Not in capital letters
    readonly Dictionary<WordId, string> _reverseOriginals = [];
    readonly Dictionary<WordId, string> _reverseBase = [];
    readonly Dictionary<string, ushort> _merged = [];
    enum Closeness { Same, WithoutAccents, Original }
    bool _isReady;
    bool _isOriginal; // The language has markers of its own

    public WordLookup() => On<LanguageChangedEvent>(_ => _isReady = false);

    static string Normalise(string s) => string.Join(' ', (s ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    public static string WithoutAccents(string s) => string.Concat(s
        .Normalize(NormalizationForm.FormD)
        .Where(x => CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark));

    // As it is written where there are no such keys, and today
    static string WithoutUmlauts(string s) => s
        .Replace("Ä", "AE", StringComparison.Ordinal)
        .Replace("Ö", "OE", StringComparison.Ordinal)
        .Replace("Ü", "UE", StringComparison.Ordinal)
        .Replace("Œ", "OE", StringComparison.Ordinal)
        .Replace("ß", "SS", StringComparison.Ordinal);

    public WordId Parse(string s) => ParseAll(s) is [[var best, ..], ..] ? best : WordId.None;

    WordId ParseOne(string s)
    {
        var key = Normalise(s);
        if (key.Length == 0)
            return WordId.None;

        if (_lookup.TryGetValue(key, out var ids))
            return ids[0];

        return _forms.TryGetValue(key, out var forms) || _forms.TryGetValue(WithoutAccents(key), out forms) ? forms[0].Id : WordId.None;
    }

    public IReadOnlyList<IReadOnlyList<WordId>> ParseAll(string s)
    {
        EnsureReady();
        var best = ParseOne(s);
        if (best.IsNone)
            return [];

        if (_isOriginal)
            return [[best]];

        var key = Normalise(s);
        var plainKey = WithoutAccents(key);
        var same = _lookup.GetValueOrDefault(key, []).Select(x => (Id: x, Closeness.Same));
        var forms = _forms.GetValueOrDefault(key, []);
        var plain = _forms.GetValueOrDefault(plainKey, []).Select(x => (x.Id, x.Closeness == Closeness.Same ? Closeness.WithoutAccents : x.Closeness));
        return same.Concat(forms).Concat(plain)
            .GroupBy(x => x.Id, x => x.Item2)
            .Select(x => (Id: x.Key, Closeness: x.Min()))
            .GroupBy(x => x.Closeness, x => x.Id)
            .OrderBy(x => x.Key)
            .Select(IReadOnlyList<WordId> (x) => x.OrderBy(y => WithoutAccents(_reverse[y]) == plainKey ? 0 : 1).ToList()) // Rather the word itself than a declined one
            .ToList();
    }

    public WordId ParseMarker(string s)
    {
        EnsureReady();
        var key = Normalise(s);
        if (_originals.TryGetValue(key, out var ids))
            return ids[0];

        var word = Parse(s);
        if (!word.IsNone || key.Length == 0)
            return word;

        // One marker of the French edition has a space too many
        key = key.Replace(" ", "", StringComparison.Ordinal);
        return _originals.FirstOrDefault(x => x.Key.Replace(" ", "", StringComparison.Ordinal) == key).Value?[0] ?? WordId.None;
    }

    public IReadOnlyList<IReadOnlyList<WordId>> GetMeanings(WordId word)
    {
        EnsureReady();
        if (!_reverse.TryGetValue(word, out var text))
            return [];

        if (_isOriginal)
        {
            return _lookup[text]
                .GroupBy(x => _reverseBase[x])
                .OrderByDescending(x => x.Key == _reverseBase[word])
                .Select(IReadOnlyList<WordId> (x) => x.ToList())
                .ToList();
        }

        return _lookup[text]
            .Select(x => _reverseOriginals[x])
            .Prepend(_reverseOriginals[word])
            .Distinct()
            .Select(IReadOnlyList<WordId> (x) => _originals[x])
            .ToList();
    }

    public ushort? GetMergedIndex(WordId word)
    {
        EnsureReady();
        return _reverseBase.TryGetValue(word, out var text) && _merged.TryGetValue(text, out var index) ? index : null;
    }

    public string GetText(WordId id, string language)
    {
        EnsureReady();
        return _reverse.TryGetValue(id, out var text) ? text : id.ToString();
    }

    public string GetShownText(WordId id)
    {
        EnsureReady();
        return _corrected.TryGetValue(id, out var text) ? text : Assets.LoadStringSafe(id);
    }

    void EnsureReady()
    {
        if (_isReady)
            return;

        _isReady = true;
        _originals.Clear();
        _lookup.Clear();
        _forms.Clear();
        _reverse.Clear();
        _corrected.Clear();
        _reverseOriginals.Clear();
        _reverseBase.Clear();
        _merged.Clear();

        var assets = Assets;
        var language = ReadVar(V.User.Gameplay.Language);
        var mods = TryResolve<IModApplier>();
        var original = mods?.GetOriginalLanguage(language) ?? language;
        var baseLanguage = mods?.GetBaseLanguage(language) ?? language;
        _isOriginal = string.Equals(original, language, StringComparison.OrdinalIgnoreCase);
        var corrections = assets.LoadWordCorrections();
        string[] GetCorrection(WordId id) => corrections?.GetString(new StringId(StringSetId.None, (ushort)id.Id))?.Split('|') ?? [];
        var words = AssetId.EnumerateAll(AssetType.Word).OrderBy(x => x.Id).Select(x => (WordId)x).ToList();
        foreach (var id in words)
        {
            var published = Normalise(assets.LoadStringSafe(id));
            if (GetCorrection(id) is [var corrected, ..] && !string.IsNullOrWhiteSpace(corrected))
                _corrected[id] = corrected.Trim();
            var text = _corrected.TryGetValue(id, out var better) ? Normalise(better) : published;
            var originalText = original == language ? published : Normalise(assets.LoadStringSafe(id, original));
            Add(_lookup, text, id);
            Add(_originals, originalText, id);
            _reverse[id] = text;
            _reverseOriginals[id] = originalText;

            // Saved games have these numbers, so they can't depend on the language
            var baseText = baseLanguage == original ? originalText : Normalise(assets.LoadStringSafe(id, baseLanguage));
            _reverseBase[id] = baseText;
            if (baseText.Length > 0)
                _merged.TryAdd(baseText, (ushort)_merged.Count);
        }

        // What somebody could type instead: a declined form, no accents, the word of the original
        if (assets.LoadWordForms() is { } forms)
            foreach (var id in words)
                foreach (var form in (forms.GetString(new StringId(StringSetId.None, (ushort)id.Id)) ?? "").Split('|'))
                    AddForm(form, id, Closeness.Same);

        foreach (var id in words)
            foreach (var form in GetCorrection(id))
                AddForm(form, id, Closeness.Same);
        foreach (var id in words)
            AddForm(_reverse[id], id, Closeness.Same);
        foreach (var id in words)
            AddForm(_reverseOriginals[id], id, Closeness.Original);
        foreach (var id in words)
            AddForm(_reverseBase[id], id, Closeness.Original);
    }

    void AddForm(string text, WordId id, Closeness closeness)
    {
        var key = Normalise(text);
        if (key.Length == 0)
            return;

        // The German list has "Käpt+n", and that is what is on the screen. Nobody would type it
        foreach (var form in new[] { key, key.Replace('+', '\'') }.Distinct())
        {
            Add(form, closeness);
            var other = closeness == Closeness.Same ? Closeness.WithoutAccents : closeness;
            Add(WithoutUmlauts(form), other);
            Add(WithoutAccents(form), other);
            Add(WithoutAccents(form).Replace("ß", "SS", StringComparison.Ordinal), other);
        }

        void Add(string form, Closeness how)
        {
            if (!_forms.TryGetValue(form, out var list))
                _forms[form] = list = [];
            if (!list.Exists(x => x.Id == id)) // The closest one comes first
                list.Add((id, how));
        }
    }

    static void Add(Dictionary<string, List<WordId>> dictionary, string text, WordId id)
    {
        if (!dictionary.TryGetValue(text, out var ids))
            dictionary[text] = ids = [];
        ids.Add(id);
    }
}
