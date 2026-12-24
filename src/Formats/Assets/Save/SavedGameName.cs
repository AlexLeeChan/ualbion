using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace UAlbion.Formats.Assets.Save;

/// <summary>
/// The name of a saved game. The original can only show the letters of its own code page and stops reading at a zero. So a name with
/// other letters is there twice: without the accents for the original, and behind the zero as it was typed.
/// </summary>
public static class SavedGameName
{
    static readonly UTF8Encoding Utf8 = new(false, true);

    public static byte[] ToBytes(string name)
    {
        name ??= "";
        var bytes = FormatUtil.BytesFrom850String(name);
        if (FormatUtil.BytesTo850String(bytes) == name)
            return bytes;

        return [.. FormatUtil.BytesFrom850String(Simplify(name)), 0, .. Utf8.GetBytes(name)];
    }

    public static string FromBytes(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        int end = Array.IndexOf(bytes, (byte)0);
        if (end < 0)
            return FormatUtil.BytesTo850String(bytes);

        var simple = FormatUtil.BytesTo850String(bytes[..end]);
        try
        {
            var name = Utf8.GetString(bytes[(end + 1)..]).TrimEnd('\0');
            return name.Length > 0 && FormatUtil.BytesTo850String(FormatUtil.BytesFrom850String(Simplify(name))) == simple ? name : simple;
        }
        catch (DecoderFallbackException) { return simple; } // Something else
    }

    static string Simplify(string name) => string.Concat(name.Select(x =>
    {
        var letter = x.ToString();
        return FormatUtil.BytesTo850String(FormatUtil.BytesFrom850String(letter)) == letter
            ? letter
            : string.Concat(letter.Normalize(NormalizationForm.FormD).Where(y => CharUnicodeInfo.GetUnicodeCategory(y) != UnicodeCategory.NonSpacingMark));
    }));
}
