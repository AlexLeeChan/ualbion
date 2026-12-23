using System.Runtime.CompilerServices;

namespace UAlbion.Api.Visual;

/// <summary>
/// The logical scale of a replacement texture.
/// An upscaled (e.g. 4x) texture keeps the on-screen size of the original when the
/// size of a sprite / UI element is derived from texel counts: logical size = pixel size / scale.
/// Set by loaders from the asset config property "LogicalScale"; 1 when unset.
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
}
