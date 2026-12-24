using System;
using System.Collections.Generic;
using SerdesNet;
using UAlbion.Config;
using UAlbion.Formats.Ids;

namespace UAlbion.Formats.Parsers;

/// <summary>
/// Names of people and monsters in a language that their sheets don't have: { "npc.12": "..." }. Saved games contain the
/// sheets, so the names can't be a part of them without tying a saved game to a language.
/// </summary>
public class CharacterNamesLoader : IAssetLoader
{
    public object Serdes(object existing, ISerdes s, AssetLoadContext context)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(context);
        if (s.IsWriting())
            throw new NotSupportedException($"{nameof(CharacterNamesLoader)} is read-only");

        var result = new Dictionary<SheetId, string>();
        foreach (var (id, name) in context.Json.Deserialize<Dictionary<string, string>>(s.Bytes(null, null, (int)s.BytesRemaining)))
            if (!string.IsNullOrWhiteSpace(name))
                result[SheetId.Parse(id)] = name;

        return result;
    }
}
