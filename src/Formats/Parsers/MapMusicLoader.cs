using System;
using SerdesNet;
using UAlbion.Config;
using UAlbion.Formats.Assets;

namespace UAlbion.Formats.Parsers;

/// <summary>Finds the lists of songs in the program of the original, see <see cref="MapMusicTable"/></summary>
public class MapMusicLoader : IAssetLoader
{
    public object Serdes(object existing, ISerdes s, AssetLoadContext context)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.IsWriting())
            throw new NotSupportedException("The program of the original can't be changed");

        return MapMusicTable.Find(s.Bytes(null, null, (int)s.BytesRemaining));
    }
}
