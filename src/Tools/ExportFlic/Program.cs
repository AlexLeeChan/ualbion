using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Config;
using UAlbion.Formats.Assets.Flic;
using UAlbion.Formats;

namespace UAlbion.Tools.ExportFlic;

class Program
{
    const string RelativePath = @"data\Exported\ENGLISH\FLICS0.XLD";
    static void Main()
    {
        var disk = new FileSystem(Directory.GetCurrentDirectory());
        var baseDir = ConfigUtil.FindBasePath(disk);
        if (baseDir == null)
            throw new InvalidOperationException("No base directory could be found.");

        var dir = Path.Combine(baseDir, RelativePath);

        var files = Directory.EnumerateFiles(dir, "*.bin");
        foreach (var file in files)
        {
            using var stream = File.OpenRead(file);
            using var s = AlbionSerdes.CreateReader(stream);
            var flic = new FlicFile(s);

            AviFile.Write(
                Path.ChangeExtension(file, "avi"),
                flic.Speed,
                flic.Width,
                flic.Height,
                AllFrames32(flic));
            // break;
        }
    }

    static IEnumerable<(uint[] Pixels, ushort Delay)> AllFrames32(FlicFile flic)
    {
        var player = flic.Play();
        var delays = flic.Chunks.OfType<FlicFrame>().Select(x => x.Delay).ToArray();
        var buffer32 = new uint[flic.Width * flic.Height];
        for (int i = 0; i < player.FrameCount; i++)
        {
            player.NextFrame();
            for (int y = 0; y < flic.Height; y++) // An AVI begins with the lowest row
                for (int x = 0; x < flic.Width; x++)
                    buffer32[(flic.Height - y - 1) * flic.Width + x] = player.Palette[player.Pixels[y * flic.Width + x]];

            yield return (buffer32, delays[i]);
        }
    }
/*
    static IEnumerable<byte[]> FrameGenerator(int width, int height)
    {
        byte[] frame = new byte[width * height * 3];
        for (byte i = 0; i < 255; i++)
        {
            Array.Fill(frame, i);
            yield return frame;
        }
    }
*/
}