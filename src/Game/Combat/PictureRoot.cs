using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Visual;

namespace UAlbion.Game.Combat;

/// <summary>
/// Finds out where something that grows out of the ground has its root in a picture. A branch that bends over also touches the
/// ground with its twigs, but where it comes out of the ground it is thickest.
/// </summary>
public static class PictureRoot
{
    const int GroundRows = 5, SmallestGap = 5; // In pixels of the original graphics

    /// <summary>How far the root is to the right of the middle, in pixels of the original graphics</summary>
    public static float Find(ITexture texture, int frame)
    {
        ArgumentNullException.ThrowIfNull(texture);
        int scale = Math.Max(1, (int)MathF.Round(TextureScale.Get(texture)));
        return texture switch
        {
            IReadOnlyTexture<byte> x => Find(x.GetRegionBuffer(frame), y => y != 0, scale),
            IReadOnlyTexture<uint> x => Find(x.GetRegionBuffer(frame), y => y >> 24 != 0, scale),
            _ => 0
        };
    }

    static float Find<T>(ReadOnlyImageBuffer<T> image, Func<T, bool> isSolid, int scale) where T : unmanaged
    {
        int lowest = -1;
        var thickness = new int[image.Width];
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                if (!isSolid(image.Buffer[y * image.Stride + x]))
                    continue;
                thickness[x]++;
                lowest = y;
            }
        }

        if (lowest < 0)
            return 0;

        var touching = new List<(int First, int Last)>(); // Whatever touches the ground, from left to right
        for (int x = 0; x < image.Width; x++)
        {
            bool touches = false;
            for (int y = Math.Max(0, lowest - GroundRows * scale + 1); y <= lowest && !touches; y++)
                touches = isSolid(image.Buffer[y * image.Stride + x]);

            if (!touches)
                continue;
            if (touching.Count > 0 && x - touching[^1].Last <= SmallestGap * scale)
                touching[^1] = (touching[^1].First, x);
            else
                touching.Add((x, x));
        }

        var (first, last) = touching.MaxBy(part => Enumerable.Range(part.First, part.Last - part.First + 1).Average(x => thickness[x]));
        return ((first + last + 1) / 2f - image.Width / 2f) / scale;
    }
}
