using UAlbion.Api.Visual;
using UAlbion.Core.Veldrid.Skybox;
using Xunit;

namespace UAlbion.Tests;

public class SkyboxColourModeTests
{
    /// <summary>
    /// The sky used to be shown as if every picture were 8-bit: the red channel of a true-colour
    /// replacement was looked up in the palette, which gave coloured noise.
    /// </summary>
    [Fact]
    public void TheShaderIsToldWhatTheTexelsMean()
    {
        var region = new Region(0, 0, 1, 1, 1, 1, 0);
        var original = new SimpleTexture<byte>(null, "original", 1, 1, [1], [region]);
        var trueColour = new SimpleTexture<uint>(null, "replacement", 1, 1, [0xff102030], [region]);
        var palette = new uint[256];
        palette[1] = 0xff102030;

        Assert.Equal(SkyboxColourMode.Palette, SkyboxColourModes.For(original));
        Assert.Equal(SkyboxColourMode.TrueColour, SkyboxColourModes.For(trueColour));
        Assert.Equal(SkyboxColourMode.ShadePalette, SkyboxColourModes.For(PaletteShadedTexture.Build(trueColour, original, palette)));
    }
}
