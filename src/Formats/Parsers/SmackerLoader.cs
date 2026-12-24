using System;
using SerdesNet;
using UAlbion.Config;
using UAlbion.Formats.Assets.Smacker;

namespace UAlbion.Formats.Parsers;

public class SmackerLoader : IAssetLoader
{
    public object Serdes(object existing, ISerdes s, AssetLoadContext context)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.IsWriting())
            throw new NotSupportedException("Smacker films can only be read");

        return new SmackerFile(s.Bytes(null, null, (int)s.BytesRemaining));
    }
}
