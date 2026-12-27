using System.Collections.Generic;
using System.IO;

namespace UAlbion.Formats.Assets.Smacker;

/// <summary>
/// A Huffman tree of the film format: a 1 is a fork (first the branch for 0, then the one for 1), a 0 is a leaf.
/// </summary>
sealed class SmackerTree
{
    const int MaxNodes = 1 << 20; // No sound file gets near to this
    const int MaxDepth = 1000; // So that a damaged film can't fill the stack

    // Forks hold the index of the branch for 1, the one for 0 comes right behind the fork. Leaves are stored as ~value.
    readonly List<int> _nodes = [];

    public delegate int LeafReader(SmackerBitReader bits);

    SmackerTree(SmackerBitReader bits, LeafReader readLeaf) => Read(bits, readLeaf, 0);

    /// <summary>A tree of bytes with the bits that mark its beginning and end. Without the first one there is no tree, everything is 0 then.</summary>
    public static SmackerTree ReadBytes(SmackerBitReader bits)
    {
        if (bits.Bit() == 0)
            return null;

        var tree = new SmackerTree(bits, static x => x.Bits(8));
        bits.Bit();
        return tree;
    }

    public static SmackerTree Read(SmackerBitReader bits, LeafReader readLeaf) => new(bits, readLeaf);

    void Read(SmackerBitReader bits, LeafReader readLeaf, int depth)
    {
        if (_nodes.Count > MaxNodes || depth > MaxDepth)
            throw new InvalidDataException("Smacker: Huffman tree is too large");

        if (bits.Bit() == 0)
        {
            _nodes.Add(~readLeaf(bits));
            return;
        }

        int fork = _nodes.Count;
        _nodes.Add(0);
        Read(bits, readLeaf, depth + 1);
        _nodes[fork] = _nodes.Count;
        Read(bits, readLeaf, depth + 1);
    }

    public int Decode(SmackerBitReader bits)
    {
        int i = 0;
        while (_nodes[i] >= 0)
            i = bits.Bit() == 0 ? i + 1 : _nodes[i];
        return ~_nodes[i];
    }
}

/// <summary>
/// A tree of 16 bit values, whose lower and upper halves have trees of their own. Three of the leaves don't stand for a value but
/// for the last, the last but one or the last but two different values.
/// </summary>
sealed class SmackerWordTree
{
    const int Recent = 1 << 16;
    readonly SmackerTree _tree;
    readonly int[] _recent = new int[3];

    public SmackerWordTree(SmackerBitReader bits)
    {
        if (bits.Bit() == 0) // The file has no use for it
            return;

        var low = SmackerTree.ReadBytes(bits);
        var high = SmackerTree.ReadBytes(bits);
        int[] escapes = [bits.Bits(16), bits.Bits(16), bits.Bits(16)];
        _tree = SmackerTree.Read(bits, x =>
        {
            int value = (low?.Decode(x) ?? 0) | (high?.Decode(x) ?? 0) << 8;
            for (int i = 0; i < escapes.Length; i++)
                if (value == escapes[i])
                    return Recent + i;
            return value;
        });
        bits.Bit();
    }

    /// <summary>Every picture begins without memory of the one before</summary>
    public void Reset() => (_recent[0], _recent[1], _recent[2]) = (0, 0, 0);

    public int Decode(SmackerBitReader bits)
    {
        if (_tree == null)
            return 0;

        int value = _tree.Decode(bits);
        if (value >= Recent)
            value = _recent[value - Recent];

        if (value != _recent[0])
            (_recent[0], _recent[1], _recent[2]) = (value, _recent[0], _recent[1]);

        return value;
    }
}
