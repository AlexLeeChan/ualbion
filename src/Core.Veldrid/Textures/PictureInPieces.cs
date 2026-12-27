using System;
using UAlbion.Api.Visual;
using Veldrid;

namespace UAlbion.Core.Veldrid.Textures;

/// <summary>Sends a picture to the graphics card, some rows at a time</summary>
sealed class PictureInPieces(ITexture texture) : IDisposable
{
    const int BytesPerPiece = 1 << 20;
    int _layer;
    int _row;

    public ITexture Texture => texture;
    public int Version { get; } = texture.Version;
    public Texture Result { get; private set; }

    /// <returns>True if that was the last piece</returns>
    public bool Send(GraphicsDevice device) => texture switch
    {
        LazyTexture<byte> x => Finish(VeldridTexture.CreateLazy(device, TextureUsage.Sampled, x)),
        LazyTexture<uint> x => Finish(VeldridTexture.CreateLazy(device, TextureUsage.Sampled, x)),
        IReadOnlyTexture<byte> x => Send(device, x, PixelFormat.R8_UNorm),
        IReadOnlyTexture<uint> x => Send(device, x, PixelFormat.R8_G8_B8_A8_UNorm),
        _ => throw new NotSupportedException($"{texture.GetType().Name} can't be sent to the graphics card")
    };

    bool Finish(Texture whole)
    {
        Result = whole;
        return true;
    }

    unsafe bool Send<T>(GraphicsDevice device, IReadOnlyTexture<T> picture, PixelFormat format) where T : unmanaged
    {
        Result ??= Create(device, format);
        var layer = picture.GetLayerBuffer(_layer);
        int rows = Math.Min(Math.Max(1, BytesPerPiece / (layer.Width * sizeof(T))), layer.Height - _row);
        var pixels = layer.Buffer[(_row * layer.Stride)..];
        if (layer.Stride != layer.Width)
        {
            var packed = new T[layer.Width * rows];
            for (int y = 0; y < rows; y++)
                pixels.Slice(y * layer.Stride, layer.Width).CopyTo(packed.AsSpan(y * layer.Width));
            pixels = packed;
        }

        fixed (T* p = pixels)
            device.UpdateTexture(Result, (IntPtr)p, (uint)(layer.Width * rows * sizeof(T)), 0, (uint)_row, 0, (uint)layer.Width, (uint)rows, 1, 0, (uint)_layer);

        _row += rows;
        if (_row >= layer.Height)
            (_layer, _row) = (_layer + 1, 0);
        return _layer >= picture.ArrayLayers;
    }

    Texture Create(GraphicsDevice device, PixelFormat format)
    {
        var result = CardObjects.Track(device.ResourceFactory, device.ResourceFactory.CreateTexture(new TextureDescription(
            (uint)texture.Width, (uint)texture.Height, 1, 1, (uint)texture.ArrayLayers, format, TextureUsage.Sampled, TextureType.Texture2D)));
        result.Name = "T_" + texture.Name;
        return result;
    }

    /// <summary>Begins again, or never comes to its end</summary>
    public void Dispose()
    {
        Result?.Dispose();
        Result = null;
        (_layer, _row) = (0, 0);
    }
}
