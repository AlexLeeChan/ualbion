using System;
using System.Collections.Generic;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Assets;

/// <summary>
/// Wrong codes in the English texts of the original, compared with the German ones that they were translated from. Only codes, no wording.
/// A translation has the same codes as the English text, so it is corrected with it.
/// </summary>
public static class OriginalTextFaults
{
    static readonly Dictionary<StringId, (string Wrong, string Right)> Corrections = new()
    {
        [new StringId(new StringSetId(AssetType.MapText, 110), 17)] = ("{INK 066}", "{INK 006}"), // The sign of the Dji-Kas. There is no colour 66, all other signs have 6
        [new StringId(new StringSetId(AssetType.EventText, 312), 8)] = ("{NAME}", "{NORS}"), // The end of the fat letters, no name
    };

    public static IEnumerable<StringId> Texts => Corrections.Keys;

    public static string Correct(StringId id, string text) =>
        text != null && Corrections.TryGetValue(id, out var x) ? text.Replace(x.Wrong, x.Right, StringComparison.Ordinal) : text;

    /// <param name="key">As in the files of a translation: talk.312.8, map.110.17</param>
    public static string Correct(string key, string text)
    {
        ArgumentNullException.ThrowIfNull(key);
        var parts = key.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[1], out var set) || !ushort.TryParse(parts[2], out var number))
            return text;

        return parts[0] switch
        {
            "map" => Correct(new StringId(new StringSetId(AssetType.MapText, set), number), text),
            "talk" => Correct(new StringId(new StringSetId(AssetType.EventText, set), number), text),
            _ => text
        };
    }
}
