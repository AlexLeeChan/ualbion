using System.Buffers.Binary;
using System.IO;

namespace UAlbion.Formats.Assets.Smacker;

/// <summary>Sound is stored as the differences between neighbouring samples, packed with a Huffman tree for each byte of a sample</summary>
static class SmackerAudio
{
    const int MaxChunk = 1 << 22; // Belongs to one picture, and these are already 23 s of the best sound that the format knows

    public static void Decode(byte[] chunk, Stream output)
    {
        int size = chunk.Length < 4 ? 0 : BinaryPrimitives.ReadInt32LittleEndian(chunk);
        if (size is < 0 or > MaxChunk)
            throw new InvalidDataException("Smacker: the sound is damaged");

        var bits = new SmackerBitReader(chunk, 4, chunk.Length - 4);
        if (bits.Bit() == 0) // Nothing in it
            return;

        int channels = bits.Bit() + 1;
        int width = bits.Bit() + 1;
        var trees = new SmackerTree[channels * width];
        for (int i = 0; i < trees.Length; i++)
            trees[i] = SmackerTree.ReadBytes(bits);

        // The first sample of the right side comes before that of the left side, the upper half before the lower one
        var last = new int[channels];
        for (int c = channels - 1; c >= 0; c--)
            last[c] = width == 1 ? bits.Bits(8) : bits.Bits(8) << 8 | bits.Bits(8);

        var result = new byte[size];
        int i2 = 0;
        for (int sample = 0; i2 + width <= size; sample++)
        {
            int c = sample % channels;
            if (sample >= channels)
            {
                int difference = Next(c * width);
                if (width == 2)
                    difference |= Next(c * width + 1) << 8;
                last[c] = last[c] + difference & (width == 1 ? 0xff : 0xffff);
            }

            result[i2++] = (byte)last[c];
            if (width == 2)
                result[i2++] = (byte)(last[c] >> 8);
        }

        output.Write(result);
        int Next(int tree) => trees[tree]?.Decode(bits) ?? 0;
    }
}
