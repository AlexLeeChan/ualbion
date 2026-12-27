using System.Collections.Generic;
using System.Linq;

namespace UAlbion.Core.Textures;

sealed class LogicalSubImage
{
    public LogicalSubImage(int id) { Id = id; }

    public int Id { get; }
    public int W { get; set; } // in texels
    public int H { get; set; } // in texels
    public int Scale { get; set; } = 1; // texels per logical pixel, the least common multiple of the components' scales
    public int Frames { get; set; }
    public bool IsAlphaTested { get; set; }
    public byte? Tint { get; set; } // Palette entry of the half transparent colour where nothing else is, null = none
    public IList<SubImageComponent> Components { get; } = [];

    public override string ToString() => $"LSI{Id} {W}x{H}:{Frames} {string.Join("; ", Components.Select(x => x.ToString()))}";
}