using System;
using System.Collections.Generic;
using System.Text.Json;
using SerdesNet;
using UAlbion.Config;
using UAlbion.Formats.Assets;

namespace UAlbion.Formats.Parsers;

/// <summary>
/// Translated texts by their numbers. They don't have to be complete. A text is either there as a whole ("5": "...") or only what is different from the original,
/// see <see cref="TextChanges"/> ("5": ["check sum", ["old", "new"]])
/// </summary>
public class TextPatchLoader : IAssetLoader
{
    public object Serdes(object existing, ISerdes s, AssetLoadContext context)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(context);
        if (s.IsWriting())
            throw new NotSupportedException($"{nameof(TextPatchLoader)} is read-only");

        if (s.BytesRemaining == 0)
            return null;

        var bytes = s.Bytes(null, null, (int)s.BytesRemaining);
        var texts = context.Json.Deserialize<Dictionary<int, JsonElement>>(bytes) ?? throw new FormatException("There are no texts in the file");
        var whole = new IntStringDictionary();
        var changes = new Dictionary<int, TextChanges>();
        foreach (var (number, text) in texts)
        {
            if (text.ValueKind == JsonValueKind.Array)
                changes[number] = text.Deserialize<TextChanges>();
            else
                whole[number] = text.GetString();
        }

        return new TextPatch(whole, changes);
    }
}
