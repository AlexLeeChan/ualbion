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
/// </summary>
public class WordLookup : GameServiceComponent<IWordLookup>, IWordLookup
{
    readonly Dictionary<string, List<WordId>> _originals = []; // The spellings of the original language
    readonly Dictionary<string, List<WordId>> _lookup = []; // Those of the current one
    readonly Dictionary<string, WordId> _forms = []; // Other ways to type them, the best one first
    readonly Dictionary<WordId, string> _reverse = [];
    readonly Dictionary<WordId, string> _reverseOriginals = [];
    readonly Dictionary<string, ushort> _merged = [];
    bool _isReady;

    public WordLookup() => On<LanguageChangedEvent>(_ => _isReady = false);

    static string Normalise(string s) => string.Join(' ', (s ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    public static string WithoutAccents(string s) => string.Concat(s
        .Normalize(NormalizationForm.FormD)
        .Where(x => CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark));

    public WordId Parse(string s)
    {
        EnsureReady();
        var key = Normalise(s);
        if (key.Length == 0)
            return WordId.None;

        if (_lookup.TryGetValue(key, out var ids))
            return ids[0];

        return _forms.TryGetValue(key, out var id) || _forms.TryGetValue(WithoutAccents(key), out id) ? id : WordId.None;
    }

    public WordId ParseMarker(string s)
    {
        EnsureReady();
        return _originals.TryGetValue(Normalise(s), out var ids) ? ids[0] : Parse(s);
    }

    public IEnumerable<WordId> GetHomonyms(WordId word)
    {
        EnsureReady();

        // Both languages can have one word for several words of the other one
        var result = new SortedSet<int>();
        var open = new Stack<WordId>([word]);
        while (open.TryPop(out var id))
        {
            if (!_reverse.TryGetValue(id, out var text) || !result.Add(id.Id))
                continue;

            foreach (var other in _lookup[text])
                open.Push(other);

            foreach (var other in _originals[_reverseOriginals[id]])
                open.Push(other);
        }

        return result.Select(x => new WordId(AssetType.Word, x));
    }

    public ushort? GetMergedIndex(WordId word)
    {
        EnsureReady();
        return _reverseOriginals.TryGetValue(word, out var text) && _merged.TryGetValue(text, out var index) ? index : null;
    }

    public string GetText(WordId id, string language)
    {
        EnsureReady();
        return _reverse.TryGetValue(id, out var text) ? text : id.ToString();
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
        _reverseOriginals.Clear();
        _merged.Clear();

        var assets = Assets;
        var language = ReadVar(V.User.Gameplay.Language);
        var original = TryResolve<IModApplier>()?.GetOriginalLanguage(language) ?? language;
        var words = AssetId.EnumerateAll(AssetType.Word).OrderBy(x => x.Id).Select(x => (WordId)x).ToList();
        foreach (var id in words)
        {
            var text = Normalise(assets.LoadStringSafe(id));
            var originalText = original == language ? text : Normalise(assets.LoadStringSafe(id, original));
            Add(_lookup, text, id);
            Add(_originals, originalText, id);
            _reverse[id] = text;
            _reverseOriginals[id] = originalText;

            // Saved games have these numbers, so they can't depend on the translation
            if (originalText.Length > 0)
                _merged.TryAdd(originalText, (ushort)_merged.Count);
        }

        // What somebody could type instead: a declined form, no accents, the word of the original
        if (assets.LoadWordForms() is { } forms)
            foreach (var id in words)
                foreach (var form in (forms.GetString(new StringId(StringSetId.None, (ushort)id.Id)) ?? "").Split('|'))
                    AddForm(form, id);

        foreach (var id in words)
            AddForm(_reverse[id], id);
        foreach (var id in words)
            AddForm(_reverseOriginals[id], id);
    }

    void AddForm(string text, WordId id)
    {
        var key = Normalise(text);
        if (key.Length == 0)
            return;

        _forms.TryAdd(key, id);
        _forms.TryAdd(WithoutAccents(key), id);
    }

    static void Add(Dictionary<string, List<WordId>> dictionary, string text, WordId id)
    {
        if (!dictionary.TryGetValue(text, out var ids))
            dictionary[text] = ids = [];
        ids.Add(id);
    }
}
