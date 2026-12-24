using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Formats.Assets.Flic;
using Xunit;

namespace UAlbion.Formats.Tests;

/// <summary>Animations made here, five points wide and two high</summary>
public class FlicTests
{
    static byte[] Chunk(ushort type, params byte[] data)
    {
        var s = new MemoryStream();
        var w = new BinaryWriter(s);
        w.Write(data.Length + 6);
        w.Write(type);
        w.Write(data);
        return s.ToArray();
    }

    static byte[] Frame(params byte[][] chunks) =>
        Chunk(0xF1FA, [(byte)chunks.Length, 0, .. new byte[8], .. chunks.SelectMany(x => x)]);

    static FlicFile Build(uint speed, ushort count, params byte[][] frames)
    {
        var s = new MemoryStream();
        var w = new BinaryWriter(s);
        w.Write(128 + frames.Sum(x => x.Length));
        w.Write((ushort)0xAF12);
        w.Write(count);
        w.Write((ushort)5); w.Write((ushort)2); w.Write((ushort)8); w.Write((ushort)3);
        w.Write(speed);
        w.Write(new byte[128 - (int)s.Position]);
        foreach (var frame in frames) w.Write(frame);
        return new FlicFile(AlbionSerdes.CreateReader(s.ToArray()));
    }

    static byte[] Run(params byte[] pixels) // All as they are
    {
        var data = new List<byte>();
        foreach (var line in pixels.Chunk(5))
            data.AddRange([1, unchecked((byte)-5), .. line]);
        return Chunk(15, data.ToArray());
    }

    [Fact]
    public void PlayerTest()
    {
        const byte skipOneLineLow = 0xff, skipOneLineHigh = 0xff; // -1
        var palette = Chunk(4, 1, 0, 0, 4, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12); // The first four colours
        var first = Frame(palette, Run(1, 2, 3, 4, 5, 6, 7, 8, 9, 10));
        var second = Frame(Chunk(7, // Only the second line changes: its last point, and two pairs of which one half stays
            1, 0, skipOneLineLow, skipOneLineHigh, 20, 0x80, 1, 0, 0, 2, 11, 0, 0, 12));
        var ring = Frame(Run(0, 0, 0, 0, 0, 31, 0, 0, 0, 32));
        var player = Build(200, 2, first, second, ring).Play();

        Assert.Equal((2, 0), (player.FrameCount, player.Count));
        Assert.Equal(0.2f, player.FrameSeconds, 3);
        Assert.Equal(new byte[10], player.Pixels); // Nothing is seen before it is asked for

        player.NextFrame();
        Assert.True(player.PaletteChanged);
        Assert.Equal([0u, 0xff060504, 0xff090807], player.Palette[..3]); // Colour 0 stays transparent
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], player.Pixels);

        player.NextFrame();
        Assert.False(player.PaletteChanged);
        Assert.Equal([1, 2, 3, 4, 5, 11, 7, 8, 12, 20], player.Pixels);

        player.NextFrame(); // From the last one to the first one there is a picture of its own
        Assert.Equal([1, 2, 3, 4, 5, 31, 7, 8, 12, 32], player.Pixels);
        Assert.Equal(3, player.Count);

        player.NextFrame(); // And then the second one again
        Assert.Equal([1, 2, 3, 4, 5, 11, 7, 8, 12, 20], player.Pixels);
    }
}
