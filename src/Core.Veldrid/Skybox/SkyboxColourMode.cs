using System;
using UAlbion.Api.Visual;

namespace UAlbion.Core.Veldrid.Skybox;

/// <summary>What the texels of the sky picture mean. The picture may be the one of the game or a true-colour replacement.</summary>
public enum SkyboxColourMode : uint
{
    Palette = 0, // 8-bit, the red channel is a palette index
    ShadePalette = 1, // PaletteShadedTexture
    TrueColour = 2,
}

public static class SkyboxColourModes
{
    public static SkyboxColourMode For(ITexture texture) => texture switch
    {
        null => SkyboxColourMode.Palette, // the default texture is 8-bit
        PaletteShadedTexture => SkyboxColourMode.ShadePalette,
        IReadOnlyTexture<uint> => SkyboxColourMode.TrueColour,
        IReadOnlyTexture<byte> => SkyboxColourMode.Palette,
        _ => throw new NotSupportedException($"A {texture.GetType().Name} cannot be shown as the sky")
    };
}
