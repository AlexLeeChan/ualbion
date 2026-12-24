namespace UAlbion.Formats.Assets.Smacker;

/// <summary>Reads bits, the lowest of each byte first. Behind the end there are only zeroes, so damaged files can't do any harm.</summary>
sealed class SmackerBitReader(byte[] data, int offset, int length)
{
    readonly int _end = offset + length;
    int _byte = offset;
    int _bit;

    public int Bit()
    {
        if (_byte >= _end)
            return 0;

        int result = (data[_byte] >> _bit) & 1;
        if (++_bit == 8)
        {
            _bit = 0;
            _byte++;
        }

        return result;
    }

    public int Bits(int count)
    {
        int result = 0;
        for (int i = 0; i < count; i++)
            result |= Bit() << i;
        return result;
    }

    public bool AtEnd => _byte >= _end;
}
