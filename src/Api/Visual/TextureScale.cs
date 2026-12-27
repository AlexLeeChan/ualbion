using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace UAlbion.Api.Visual;

/// <summary>
/// The logical scale of a replacement texture: how many of its texels cover one texel of the original.
/// Set by loaders from the asset config property "LogicalScale"; 1 when unset.
///
/// THE RULE: everything that derives a size or a position on screen from a picture must use
/// <see cref="LogicalSize(ITexture, int)"/>, never Region.Size / Width / Height. Those count texels
/// and are only for code that copies pixels or computes texture coordinates.
/// </summary>
public static class TextureScale
{
    sealed class Box(float value) { public float Value { get; } = value; }
    static readonly ConditionalWeakTable<object, Box> Scales = new();

    public static void Set(object texture, float scale)
    {
        if (texture == null || scale <= 0) return;
        Scales.AddOrUpdate(texture, new Box(scale));
    }

    public static float Get(object texture) =>
        texture != null && Scales.TryGetValue(texture, out var box) ? box.Value : 1.0f;

    /// <summary>The size of a frame in the pixels of the original graphics, whatever the resolution of the texture.</summary>
    public static Vector2 LogicalSize(this ITexture texture, int frame = 0)
    {
        ArgumentNullException.ThrowIfNull(texture);
        return texture.LogicalSize(texture.Regions[frame]);
    }

    /// <summary>The size of a region of the texture in the pixels of the original graphics.</summary>
    public static Vector2 LogicalSize(this ITexture texture, Region region)
    {
        ArgumentNullException.ThrowIfNull(region);
        return region.Size / Get(texture);
    }
}
