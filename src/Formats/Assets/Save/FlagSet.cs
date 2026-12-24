using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SerdesNet;
using UAlbion.Api;
using UAlbion.Formats.Ids;

namespace UAlbion.Formats.Assets.Save;

public class FlagSet
{
    readonly BitArray _set;
    public int BitsPerMap { get; }
    public int Count => _set.Count;
    public int PackedSize => (Count + 7) / 8;

    public IEnumerable<int> ActiveFlagIndices // Debugging convenience property
    {
        get
        {
            for (int i = 0; i < _set.Count; i++)
            {
                if (_set[i])
                    yield return i;
            }
        }
    }

    public FlagSet(int mapCount, int bitsPerMap)
    {
        BitsPerMap = bitsPerMap;
        _set = new BitArray(mapCount * bitsPerMap);
    }

    public FlagSet(int count)
    {
        BitsPerMap = 0;
        _set = new BitArray(count);
    }

    public bool this[int i]
    {
        get => i >= 0 && i < Count && _set[i];
        set
        {
            if(i < Count)
                _set[i] = value;
        }
    }

    public bool GetFlag(int i) => i >= 0 && i < Count && _set[i];

    // The numbers of the maps begin with 1, the flags with those of map 1
    public bool GetFlag(MapId mapId, int i) => GetFlag((mapId.Id - 1) * BitsPerMap + i);

    public IEnumerable<(int Map, int Number)> MapFlags => ActiveFlagIndices.Select(i => (i / BitsPerMap + 1, i % BitsPerMap));
    public void SetMapFlags(IEnumerable<(int Map, int Number)> flags)
    {
        ArgumentNullException.ThrowIfNull(flags);
        _set.SetAll(false);
        foreach (var (map, number) in flags)
            SetFlag((map - 1) * BitsPerMap + number, true);
    }

    public void SetFlag(MapId mapId, int i, bool value)
    {
        if (i < 0)
        {
            ApiUtil.Assert($"Tried to set negative bit {i} for map {mapId}");
            return;
        }

        if (i >= BitsPerMap) // STATE-06: == BitsPerMap is the next map's first bit
        {
            ApiUtil.Assert($"Tried to set bit {i} for map {mapId}, but each map only contains {BitsPerMap}");
            return;
        }

        int index = (mapId.Id - 1) * BitsPerMap + i;
        if (index < 0 || index >= Count) // STATE-06: == Count is one past the end
        {
            ApiUtil.Assert($"Tried to set bit {i} for map {mapId} (num {mapId.Id}), but there are only enough bits allocated for {Count/BitsPerMap} maps");
            return;
        }

        SetFlag(index, value);
    }

    public void SetFlag(int i, bool value)
    {
        if (i < 0 || i >= Count)
        {
            ApiUtil.Assert($"Tried to set out of range flag {i} (max allowed is {Count - 1})");
            return;
        }

        _set[i] = value;
    }

    public byte[] GetPacked()
    {
        // TODO: Check if .CopyTo will work
        var packed = new byte[PackedSize];
        for (int i = 0; i < Count; i++)
            packed[i >> 3] |= (byte)((_set[i] ? 1 : 0) << (i & 7));

        return packed;
    }

    public void SetPacked(byte[] packed)
    {
        ArgumentNullException.ThrowIfNull(packed);
        if (packed.Length != PackedSize)
            throw new ArgumentException($"Expected {PackedSize} bytes, but given {packed.Length}");

        for (int i = 0; i < Count; i++)
        {
            bool value = (packed[i >> 3] & (1 << (i & 7))) != 0;
            _set[i] = value;
        }
    }

    public void Serdes(string name, ISerdes s)
    {
        ArgumentNullException.ThrowIfNull(s);

        if (s.IsReading())
            SetPacked(s.Bytes(name, null, PackedSize));
        else
            s.Bytes(name, GetPacked(), PackedSize);

        if (s.IsCommenting())
            Describe(s);
    }

    void Describe(ISerdes s)
    {
        var sb = new StringBuilder();
        int lastMap = -1;
        int printCount = 0;
        for (int i = 0; i < Count; i++)
        {
            if (!_set[i])
                continue;

            if (BitsPerMap > 0)
            {
                var map = i / BitsPerMap + 1;
                var offset = i % BitsPerMap;
                if (map != lastMap)
                {
                    s.Comment(sb.ToString());
                    sb.Clear();
                    sb.Append($"{new MapId(map)} ({map}): ");
                    lastMap = map;
                }

                sb.Append(offset);
                sb.Append(' ');
            }
            else
            {
                sb.Append(i);
                sb.Append(' ');
                printCount++;
                if (printCount > 16)
                {
                    s.Comment(sb.ToString());
                    sb.Clear();
                    printCount = 0;
                }
            }
        }
        s.Comment(sb.ToString());
    }
}
