using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using UAlbion.Api.Eventing;
using UAlbion.Formats;

namespace UAlbion.Game.Veldrid.Assets;

public class PictureDecoder : ServiceComponent<IPictureDecoder>, IPictureDecoder
{
    readonly DecoderOptions _options = new() { SkipMetadata = true };

    /// <summary>The very first picture takes a quarter of a second longer than all the others, as its code has to be translated first. Better now than in the first film</summary>
    protected override void Subscribed()
    {
        if (TryResolve<IModApplier>()?.HasHd == true)
            new Thread(() =>
            {
                try { WarmUp(); }
#pragma warning disable CA1031 // On a thread of its own it would end the program, and nothing is lost without it
                catch (Exception e)
#pragma warning restore CA1031
                {
                    Enqueue(new LogEvent(LogLevel.Warning, $"The HD films could not be prepared, the first one may begin with pictures of the original: {e.Message}")); // Told on the thread of the game
                }
            }) { IsBackground = true, Name = "First picture", Priority = ThreadPriority.BelowNormal }.Start();
    }

    protected virtual void WarmUp()
    {
        using var image = new Image<Rgba32>(64, 64);
        using var stream = new MemoryStream();
        image.Save(stream, new JpegEncoder { ColorType = JpegEncodingColor.YCbCrRatio444 });
        for (int i = 0; i < 40; i++) // After some of them it is translated once more, better
            DecodeJpeg(stream.GetBuffer(), (int)stream.Length, image.Width, image.Height, new uint[64 * 64]);
    }

    public void DecodeJpeg(byte[] jpeg, int length, int width, int height, Span<uint> target)
    {
        ArgumentNullException.ThrowIfNull(jpeg);
        using var stream = new MemoryStream(jpeg, 0, length, false);
        var info = JpegDecoder.Instance.Identify(_options, stream); // First: nobody wants to find room for 65535 x 65535 points
        if (info.Width != width || info.Height != height)
            throw new InvalidDataException($"it has {info.Width}x{info.Height} points, and not {width}x{height}");

        stream.Position = 0;
        using var image = JpegDecoder.Instance.Decode<Rgba32>(_options, stream);
        image.CopyPixelDataTo(MemoryMarshal.Cast<uint, Rgba32>(target[..(width * height)]));
    }
}
