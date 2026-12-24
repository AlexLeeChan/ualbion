using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Formats.Assets.Smacker;
using Xunit;

namespace UAlbion.Formats.Tests;

/// <summary>Films written by the small encoder below, so that no file of the game is needed</summary>
public class SmackerTests
{
    sealed class BitWriter
    {
        readonly List<byte> _bytes = [];
        int _count;

        public BitWriter Bits(int value, int count)
        {
            for (int i = 0; i < count; i++, _count++)
            {
                if (_count % 8 == 0) _bytes.Add(0);
                _bytes[^1] |= (byte)((value >> i & 1) << _count % 8);
            }
            return this;
        }

        public byte[] ToArray(int alignment = 1)
        {
            while (_bytes.Count % alignment != 0) _bytes.Add(0);
            return _bytes.ToArray();
        }
    }

    /// <summary>A tree that is a list: the first value has the code 0, the next one 10, then 110 and so on</summary>
    sealed class ListTree(params int[] values)
    {
        public void Write(BitWriter w, Action<int> writeLeaf)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (i < values.Length - 1) w.Bits(1, 1);
                w.Bits(0, 1);
                writeLeaf(values[i]);
            }
        }

        public void WriteBytes(BitWriter w)
        {
            w.Bits(1, 1);
            Write(w, x => w.Bits(x, 8));
            w.Bits(0, 1);
        }

        public void Encode(BitWriter w, int value)
        {
            int index = Array.IndexOf(values, value);
            Assert.True(index >= 0, $"{value} is not in the tree");
            for (int i = 0; i < index; i++) w.Bits(1, 1);
            if (index < values.Length - 1) w.Bits(0, 1);
        }

        public static void WriteWords(BitWriter w, ListTree words, int[] escapes, int[] all)
        {
            var low = new ListTree(all.Select(x => x & 0xff).Distinct().ToArray());
            var high = new ListTree(all.Select(x => x >> 8).Distinct().ToArray());
            w.Bits(1, 1);
            low.WriteBytes(w);
            high.WriteBytes(w);
            foreach (var escape in escapes) w.Bits(escape, 16);
            words.Write(w, x => { low.Encode(w, x & 0xff); high.Encode(w, x >> 8); });
            w.Bits(0, 1);
        }
    }

    const int Last = 0xfff0; // Leaves for the last, last but one and last but two values
    static readonly int[] Escapes = [Last, Last + 1, Last + 2];
    static ListTree Words(BitWriter w, params int[] values)
    {
        var tree = new ListTree(values);
        ListTree.WriteWords(w, tree, Escapes, values);
        return tree;
    }

    static byte[] Film(int width, int height, int rate, uint audioRate, byte[] trees, params (byte Type, byte[] Data)[] frames)
    {
        var s = new MemoryStream();
        var w = new BinaryWriter(s);
        w.Write("SMK2"u8);
        w.Write(width); w.Write(height); w.Write(frames.Length); w.Write(rate); w.Write(0);
        w.Write(new byte[28]);
        w.Write(trees.Length); w.Write(new byte[16]);
        w.Write(audioRate); w.Write(new byte[24 + 4]);
        foreach (var f in frames) w.Write(f.Data.Length | 1); // The lowest bits mean something else
        foreach (var f in frames) w.Write(f.Type);
        w.Write(trees);
        foreach (var f in frames) w.Write(f.Data);
        return s.ToArray();
    }

    static byte[] Join(params byte[][] parts) => parts.SelectMany(x => x).ToArray();

    [Fact]
    public void PicturesTest()
    {
        const int fill = 3, two = 0, full = 1, skip = 2;
        var t = new BitWriter();
        var maps = Words(t, 0b1000_0100_0010_0001, 0x00ff);
        var colours = Words(t, 0x0705, Last, Last + 1, 0x0906);
        var pixels = Words(t, 0x0201, 0x0403);
        var types = Words(t, 9 << 8 | fill, 1 << 2 | two, full, skip | 2 << 2, 1 << 2 | fill | 4 << 8);

        // First picture: a filled block, two of two colours, one of single pixels
        var a = new BitWriter();
        types.Encode(a, 9 << 8 | fill);
        types.Encode(a, 1 << 2 | two);
        colours.Encode(a, 0x0705); maps.Encode(a, 0b1000_0100_0010_0001);
        colours.Encode(a, 0x0906); maps.Encode(a, 0x00ff);
        types.Encode(a, full);
        for (int i = 0; i < 4; i++) { pixels.Encode(a, 0x0403); pixels.Encode(a, 0x0201); }

        // Second one: three stay, the last changes. The memory of the first picture must be forgotten: "the last colours" are 0 now.
        var b = new BitWriter();
        types.Encode(b, skip | 2 << 2);
        types.Encode(b, 1 << 2 | two);
        colours.Encode(b, Last); maps.Encode(b, 0x00ff);

        // Third one: 5/7, then 6/9, then the last but one = 5/7 again
        var c = new BitWriter();
        types.Encode(c, 1 << 2 | two);
        colours.Encode(c, 0x0705); maps.Encode(c, 0x00ff);
        colours.Encode(c, 0x0906); maps.Encode(c, 0x00ff);
        types.Encode(c, 1 << 2 | two);
        colours.Encode(c, Last + 1); maps.Encode(c, 0x00ff);
        colours.Encode(c, Last); maps.Encode(c, 0x00ff);

        byte[] palette = [0, 63, 0, 32, 0x80 | 1, 1, 2, 3, 0, 0, 0, 0]; // Colour 0, two that stay, colour 3
        palette[0] = (byte)(palette.Length / 4);
        byte[] palette2 = [3, 0x40, 3, 0x80 | 1, 63, 63, 63, 0x40, 3, 0x80 | 9, 0, 0]; // The first and the fifth one are what the fourth one was, which changes itself

        var film = new SmackerFile(Film(8, 8, -10000, 0, t.ToArray(4),
            (1, Join(palette, a.ToArray(4))), (1, Join(palette2, b.ToArray(4))), (0, c.ToArray(4))));
        Assert.Equal((8, 8, 3, 0.1, 0), (film.Width, film.Height, film.FrameCount, film.FrameSeconds, film.SampleRate));
        Assert.Equal(0.3, film.DurationSeconds, 6);

        var player = film.Play();
        Assert.Equal(-1, player.Frame);
        Assert.True(player.NextFrame());
        Assert.True(player.PaletteChanged);
        Assert.Equal([0xff8200ffu, 0xff000000, 0xff000000, 0xff0c0804], player.Palette[..4]);
        Assert.Equal(
        [
            9, 9, 9, 9, 7, 5, 5, 5,
            9, 9, 9, 9, 5, 7, 5, 5,
            9, 9, 9, 9, 5, 5, 7, 5,
            9, 9, 9, 9, 5, 5, 5, 7,
            9, 9, 9, 9, 1, 2, 3, 4,
            9, 9, 9, 9, 1, 2, 3, 4,
            6, 6, 6, 6, 1, 2, 3, 4,
            6, 6, 6, 6, 1, 2, 3, 4
        ], player.Pixels);

        Assert.True(player.NextFrame());
        Assert.Equal([0xff0c0804u, 0xff000000, 0xff000000, 0xffffffff, 0xff0c0804], player.Palette[..5]);
        Assert.Equal([7, 5, 5, 5], player.Pixels[4..8]);
        Assert.Equal(new byte[4], player.Pixels[60..64]);

        Assert.True(player.NextFrame());
        Assert.False(player.PaletteChanged);
        Assert.Equal([7, 7, 7, 7, 9, 9, 9, 9], player.Pixels[..8]);
        Assert.Equal([5, 5, 5, 5, 5, 5, 5, 5], player.Pixels[56..64]);
        Assert.False(player.NextFrame());
        Assert.Equal(2, player.Frame);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SoundTest(bool stereo, bool wide)
    {
        int[] samples = wide ? [1000, -1000, 1003, -1258, 900, -1258, 900, 7] : [128, 10, 131, 9, 125, 9, 125, 200];
        int channels = stereo ? 2 : 1;
        int mask = wide ? 0xffff : 0xff;
        var differences = Enumerable.Range(channels, samples.Length - channels).Select(i => (i % channels, samples[i] - samples[i - channels] & mask)).ToArray();

        var w = new BitWriter().Bits(1, 1).Bits(stereo ? 1 : 0, 1).Bits(wide ? 1 : 0, 1);
        var trees = new List<ListTree>();
        for (int c = 0; c < channels; c++)
        {
            var own = differences.Where(x => x.Item1 == c).Select(x => x.Item2).ToArray();
            trees.Add(new ListTree(own.Select(x => x & 0xff).Distinct().ToArray()));
            if (wide) trees.Add(new ListTree(own.Select(x => x >> 8).Distinct().ToArray()));
        }

        trees.ForEach(x => x.WriteBytes(w));
        for (int c = channels - 1; c >= 0; c--)
            if (wide) w.Bits(samples[c] >> 8, 8).Bits(samples[c], 8);
            else w.Bits(samples[c], 8);

        foreach (var (c, d) in differences)
        {
            if (wide) { trees[c * 2].Encode(w, d & 0xff); trees[c * 2 + 1].Encode(w, d >> 8); }
            else trees[c].Encode(w, d);
        }

        var packed = w.ToArray(4);
        int size = samples.Length * (wide ? 2 : 1);
        var chunk = Join(BitConverter.GetBytes(packed.Length + 8), BitConverter.GetBytes(size), packed);
        uint rate = 0xc000_0000 | (wide ? 0x2000_0000u : 0) | (stereo ? 0x1000_0000u : 0) | 22050;

        var film = new SmackerFile(Film(4, 4, 100, rate, new byte[4], (2, chunk), (0, new byte[4]), (2, chunk)));
        Assert.Equal((22050, wide, stereo, 0.1), (film.SampleRate, film.AudioIs16Bit, film.AudioIsStereo, film.FrameSeconds));
        var expected = wide ? samples.SelectMany(x => BitConverter.GetBytes((short)x)).ToArray() : samples.Select(x => (byte)x).ToArray();
        Assert.Equal(Join(expected, expected), film.DecodeAudio());
    }

    [Fact]
    public void DamagedFilmTest()
    {
        var good = Film(4, 4, 100, 0, new byte[4], (0, new byte[4]), (0, new byte[4]));
        Assert.Equal(2, new SmackerFile(good).FrameCount);
        Assert.Throws<InvalidDataException>(() => new SmackerFile(good[..^4])); // The last picture is missing
        Assert.Throws<InvalidDataException>(() => new SmackerFile(good[..50]));
        Assert.Throws<InvalidDataException>(() => new SmackerFile(new byte[500]));

        var badPalette = Film(4, 4, 100, 0, new byte[4], (1, [200, 0, 0, 0]));
        Assert.Throws<InvalidDataException>(() => new SmackerFile(badPalette).Play().NextFrame());

        // Files that claim to be much longer than they are
        var endless = (byte[])good.Clone();
        BitConverter.GetBytes(int.MaxValue).CopyTo(endless, 12);
        BitConverter.GetBytes(1).CopyTo(endless, 20);
        Assert.Throws<InvalidDataException>(() => new SmackerFile(endless));
        var loud = Film(4, 4, 100, 0xc0000000 | 22050, new byte[4], (2, [12, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0]));
        Assert.Throws<InvalidDataException>(() => new SmackerFile(loud).DecodeAudio());

        var random = new Random(1);
        for (int i = 0; i < 500; i++) // Anything may be shown, but it has to end
        {
            var noise = new byte[400];
            random.NextBytes(noise);
            var film = new SmackerFile(Film(8, 8, 100, 0xc0000000 | 22050, noise, (2, Join([100, 0, 0, 0, 50, 0, 0, 0], noise[..192]))));
            try { film.Play().NextFrame(); } catch (InvalidDataException) { }
            try { film.DecodeAudio(); } catch (InvalidDataException) { }
        }
    }
}
