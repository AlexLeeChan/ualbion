using System;
using UAlbion.Api.Visual;
using UAlbion.Formats.Assets;

namespace UAlbion.Formats;

/// <summary>
/// A true-colour replacement that has to follow the palette (asset property "FollowPalette"). It is applied on top of
/// the 8-bit picture of the next lower mod, because only that one knows which palette entry belongs to which place.
/// </summary>
public class PaletteShadedPatch : IPatch
{
    readonly IReadOnlyTexture<uint> _replacement;
    readonly AlbionPalette _palette;

    public PaletteShadedPatch(IReadOnlyTexture<uint> replacement, AlbionPalette palette)
    {
        _replacement = replacement ?? throw new ArgumentNullException(nameof(replacement));
        _palette = palette ?? throw new ArgumentNullException(nameof(palette));
    }

    public object Apply(object asset)
    {
        if (asset is not IReadOnlyTexture<byte> original)
            return _replacement; // Nothing to learn from, show the picture as it is.

        return (object)PaletteShadedTexture.Build(_replacement, original, _palette.GetPaletteAtTime(0)) ?? _replacement;
    }
}
