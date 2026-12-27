using System;
using System.Collections.Generic;
using SerdesNet;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Ids;

namespace UAlbion.Formats.Parsers;

/// <summary>
/// Names of people and monsters in a language that their sheets don't have: { "npc.12": "..." }. Saved games contain the
/// sheets, so the names can't be a part of them without tying a saved game to a language.
/// </summary>
public class CharacterNamesLoader : Component, IAssetLoader
{
    public object Serdes(object existing, ISerdes s, AssetLoadContext context)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(context);
        if (s.IsWriting())
            throw new NotSupportedException($"{nameof(CharacterNamesLoader)} is read-only");

        var result = new Dictionary<SheetId, string>();
        var names = context.Json.Deserialize<Dictionary<string, string>>(s.Bytes(null, null, (int)s.BytesRemaining)) ?? throw new FormatException("There are no names in the file");
        foreach (var (id, name) in names)
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;

            try { result[SheetId.Parse(id)] = name; }
            catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                Warn($"[Language] Nobody is \"{id}\", the name \"{name}\" is left out: {e.Message}");
            }
        }

        return result;
    }
}
