using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;

namespace UAlbion.Game.Text;

public class WordLookup : GameServiceComponent<IWordLookup>, IWordLookup
{
    readonly Dictionary<string, List<WordId>> _lookup = [];
    readonly Dictionary<WordId, string> _reverse = [];
    readonly Dictionary<string, ushort> _merged = [];

    // DLG-01: clear BOTH maps on language change so they can't desync (a stale _reverse hit
    // with an empty _lookup made GetHomonyms throw KeyNotFoundException).
    public WordLookup() => On<LanguageChangedEvent>(_ => { _lookup.Clear(); _reverse.Clear(); _merged.Clear(); });
    public WordId Parse(string s)
    {
        if (string.IsNullOrEmpty(s))
            return WordId.None;

        if (_lookup.Count == 0)
            Rebuild();

        var key = s.Trim().ToUpperInvariant();
        return _lookup.TryGetValue(key, out var ids)
            ? ids[0]
            : WordId.None;
    }

    public IEnumerable<WordId> GetHomonyms(WordId word)
    {
        if (_lookup.Count == 0)
            Rebuild();
        return _reverse.TryGetValue(word, out var text) && _lookup.TryGetValue(text, out var ids)
            ? ids
            : Array.Empty<WordId>();
    }

    public ushort? GetMergedIndex(WordId word)
    {
        if (_lookup.Count == 0)
            Rebuild();
        return _reverse.TryGetValue(word, out var text) && _merged.TryGetValue(text, out var index) ? index : null;
    }

    public string GetText(WordId id, string language) 
        => _reverse.TryGetValue(id, out var text) ? text : id.ToString();

    void Rebuild()
    {
        _reverse.Clear();
        _merged.Clear();

        var assets = Assets;
        foreach (var id in AssetId.EnumerateAll(AssetType.Word).OrderBy(x => x.Id))
        {
            var text = assets.LoadStringSafe(id).Trim().ToUpperInvariant();
            if (!_lookup.TryGetValue(text, out var ids))
            {
                ids = [];
                _lookup[text] = ids;
            }

            if (text.Length > 0)
                _merged.TryAdd(text, (ushort)_merged.Count);

            ids.Add(id);
            _reverse[id] = text;
        }
    }
}
