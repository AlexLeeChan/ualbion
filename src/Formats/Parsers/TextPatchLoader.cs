using System;
using SerdesNet;
using UAlbion.Config;
using UAlbion.Formats.Assets;

namespace UAlbion.Formats.Parsers;

/// <summary>Translated texts by their numbers. They don't have to be complete</summary>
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
        return new TextPatch(context.Json.Deserialize<IntStringDictionary>(bytes) ?? throw new FormatException("There are no texts in the file"));
    }
}
