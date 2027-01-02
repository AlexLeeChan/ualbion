using System;
using System.Security.Cryptography;
using SerdesNet;
using UAlbion.Config;
using UAlbion.Formats.Assets.Flic;

namespace UAlbion.Formats.Parsers;

public class FlicLoader : IAssetLoader
{
    public object Serdes(object existing, ISerdes s, AssetLoadContext context)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.IsWriting())
            throw new NotSupportedException("FLIC animations can only be read");

        var bytes = s.Bytes(null, null, (int)s.BytesRemaining);
        using var reader = AlbionSerdes.CreateReader(bytes);
        return new FlicFile(reader) { Digest = SHA256.HashData(bytes) };
    }
}
