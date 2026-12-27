using UAlbion.Api.Visual;

namespace UAlbion.Core.Textures;

sealed class SubImageComponent
{
    public ITexture Texture { get; set; }
    public int X { get; set; } // X, Y, W and H are in logical pixels
    public int Y { get; set; }
    public int? W { get; set; }
    public int? H { get; set; }
    public byte Alpha { get; set; } = 0xff;
    public byte? TransparentColor { get; set; }
    public bool IsMarked { get; set; }
    public int[] Regions { get; set; } // null = use all regions in Texture
    public override string ToString() => $"({X}, {Y}) {Texture}";
}