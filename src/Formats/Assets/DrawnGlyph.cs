using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Visual;

namespace UAlbion.Formats.Assets;

/// <summary>
/// A letter that the pictures of the original font don't have. It can be made out of one that is there, so that it looks like all the
/// others in every edition of the game: some rows of that letter are left out to make room for an accent.
/// </summary>
public class DrawnGlyph
{
    /// <summary>The letter below the accent, 0 if there is none</summary>
    public char Base { get; set; }

    /// <summary>Rows of that letter that are left out, counted from above</summary>
    public List<int> Drop { get; set; } = [];

    /// <summary>What is above the rest of the letter. The digits are the shades of the font, anything else is empty</summary>
    public List<string> Rows { get; set; } = [];

    /// <summary>What is below the rest of the letter</summary>
    public List<string> Below { get; set; } = [];

    /// <summary>So many rows are above the others letters, in the space between two lines</summary>
    public int Top { get; set; }

    public byte[] Draw(ReadOnlyImageBuffer<byte> letter, int height, out int width)
    {
        static byte[] ParseRow(string row) => (row ?? "").Select(c => char.IsAsciiDigit(c) ? (byte)(c - '0') : (byte)0).ToArray();
        var rows = Rows.Select(ParseRow).ToList();
        for (int y = 0; Base != 0 && y < letter.Height; y++)
            if (!Drop.Contains(y))
                rows.Add(letter.GetRow(y).ToArray());

        rows.AddRange(Below.Select(ParseRow));
        if (rows.Count != height + Top)
            throw new FormatException($"A drawn letter with {rows.Count} rows instead of {height + Top}");

        width = Math.Max(1, rows.Max(x => x.Length));
        var result = new byte[width * rows.Count];
        for (int y = 0; y < rows.Count; y++)
            rows[y].CopyTo(result, y * width);
        return result;
    }
}
