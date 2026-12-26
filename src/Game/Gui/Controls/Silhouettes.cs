using System;
using System.Linq;
using System.Runtime.CompilerServices;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;

namespace UAlbion.Game.Gui.Controls;

/// <summary>The shapes of pictures, filled with a single colour. Every picture is only converted once</summary>
public static class Silhouettes
{
    static readonly ConditionalWeakTable<ITexture, ITexture> Known = new();

    public static ITexture Get(ITexture texture, CommonColor color)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if (Known.TryGetValue(texture, out var known) && known is SimpleTexture<byte> { PixelData: var pixels } && pixels.IndexOf((byte)color) >= 0)
            return known;

        var result = new SimpleTexture<byte>(texture.Id, $"{texture.Name} in {color}", texture.Width, texture.Height, texture.Regions.Select(x => new Region(x.X, x.Y, x.Width, x.Height, texture.Width, texture.Height, 0)));
        var target = result.MutablePixelData;
        for (int i = 0; i < target.Length; i++)
            if (IsOpaque(texture, i))
                target[i] = (byte)color;

        TextureScale.Set(result, TextureScale.Get(texture));
        Known.AddOrUpdate(texture, result);
        return result;
    }

    static bool IsOpaque(ITexture texture, int index) => texture switch
    {
        PaletteShadedTexture shaded => PaletteShadedTexture.PaletteIndex(shaded.PixelData[index]) != 0,
        IReadOnlyTexture<uint> colours => colours.PixelData[index] >> 24 != 0,
        IReadOnlyTexture<byte> indices => indices.PixelData[index] != 0,
        _ => false
    };
}
