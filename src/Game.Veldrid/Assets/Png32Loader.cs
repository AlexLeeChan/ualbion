using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SerdesNet;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Config.Properties;
using UAlbion.Core.Veldrid.Textures;
using UAlbion.Formats;
using UAlbion.Formats.Parsers;

namespace UAlbion.Game.Veldrid.Assets;

public class Png32Loader : Component, IAssetLoader<IReadOnlyTexture<uint>>
{
    static byte[] Write(PngEncoder encoder, IReadOnlyTexture<uint> existing, int frameNum)
    {
        var frame = existing.Regions[frameNum];
        var buffer = new ReadOnlyImageBuffer<uint>(
            frame.Width,
            frame.Height,
            existing.Width,
            existing.PixelData.Slice(frame.PixelOffset, frame.PixelLength));

        using Image<Rgba32> image = ImageSharpUtil.ToImageSharp(buffer);
        return FormatUtil.BytesFromStream(stream => encoder.Encode(image, stream));
    }

    static SimpleTexture<uint> Read(AssetId id, List<Image<Rgba32>> images)
    {
        int totalWidth = images.Max(x => x.Width);
        int totalHeight = images.Sum(x => x.Height);
        var pixels = new uint[totalWidth * totalHeight];
        var frames = new List<Region>();
        int currentY = 0;
        for (int i = 0; i < images.Count; i++)
        {
            Image<Rgba32> image = images[i];
            image.ProcessPixelRows(p =>
            {
                frames.Add(new Region(0, currentY, p.Width, p.Height, totalWidth, totalHeight, 0));
                for (int row = 0; row < p.Height; row++)
                {
                    var rgbaSpan = p.GetRowSpan(row);
                    var fromSpan = MemoryMarshal.Cast<Rgba32, uint>(rgbaSpan);
                    // Copy one row at a time: the destination row length must be p.Width, not the
                    // full remaining buffer (a longer length makes AsSpan throw for any row > 0).
                    var toSpan = pixels.AsSpan((currentY + row) * totalWidth, p.Width);
                    fromSpan.CopyTo(toSpan);
                }
                currentY += image.Height;
            });
        }

        return new SimpleTexture<uint>(id, id.ToString(), totalWidth, totalHeight, pixels, frames);
    }

    public IReadOnlyTexture<uint> Serdes(IReadOnlyTexture<uint> existing, ISerdes s, AssetLoadContext context)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(context);

        if (s.IsWriting())
        {
            ArgumentNullException.ThrowIfNull(existing);

            var encoder = new PngEncoder();
            PackedChunks.Pack(s, existing.Regions.Count, frameNum => Write(encoder, existing, frameNum));
            return existing;
        }

        // Read
        var decoder = PngDecoder.Instance;
        var options = new PngDecoderOptions();
        var images = new List<Image<Rgba32>>();

        try
        {
            foreach (var (bytes, _) in PackedChunks.Unpack(s))
            {
                using var stream = new MemoryStream(bytes);
                images.Add(decoder.Decode<Rgba32>(options, stream));
            }

            var texture = Read(context.AssetId, images);
            int logicalScale = context.GetProperty(AssetProps.LogicalScale);
            if (logicalScale > 1)
                TextureScale.Set(texture, logicalScale);
            return texture;
        }
        finally { foreach (var image in images) image.Dispose(); }
    }

    public object Serdes(object existing, ISerdes s, AssetLoadContext context)
    {
        var texture = Serdes((IReadOnlyTexture<uint>)existing, s, context);
        if (s.IsWriting() || !context.GetProperty(AssetProps.FollowPalette))
            return texture;

        var palette = context.PaletteId.IsNone ? null : Resolve<IAssetManager>().LoadPalette(context.PaletteId);
        if (palette == null)
        {
            Warn($"{context.AssetId} should follow the palette, but it is not known which palette it was painted with (\"{context.PaletteId}\")");
            return texture;
        }

        return new PaletteShadedPatch(texture, palette);
    }
}