using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace UAlbion.Formats;

/// <summary>One place in a text</summary>
/// <param name="Old">What stands there</param>
/// <param name="New">What comes instead</param>
/// <param name="Skipped">How often the same stands before it in the text</param>
public readonly record struct TextChange(string Old, string New, int Skipped = 0);

/// <summary>
/// The corrections of a text, without the text itself: which words are replaced by which. In a file: [ "check sum", ["old", "new"], ["old", "new", 2] ]. The check
/// sum belongs to the original. If the player's text is another one (another edition, another mod) nothing is changed.
/// </summary>
[JsonConverter(typeof(Converter))]
public sealed partial class TextChanges(string checkSum, IReadOnlyList<TextChange> changes)
{
    public string CheckSum { get; } = checkSum ?? throw new ArgumentNullException(nameof(checkSum));
    public IReadOnlyList<TextChange> Changes { get; } = changes ?? throw new ArgumentNullException(nameof(changes));

    /// <summary>The first 8 of the 64 digits of SHA-256</summary>
    public static string CheckSumOf(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text ?? "")), 0, 4);

    /// <summary>Null if it isn't the text that was corrected</summary>
    public string Apply(string original)
    {
        if (original == null || CheckSumOf(original) != CheckSum)
            return null;

        var result = new StringBuilder();
        int done = 0;
        foreach (var change in Changes)
        {
            int position = Find(original, change);
            if (position < done) // Not there, or in what has been replaced already: somebody has written the file by hand
                return null;

            result.Append(original, done, position - done).Append(change.New);
            done = position + change.Old.Length;
        }

        return result.Append(original, done, original.Length - done).ToString();
    }

    static int Find(string text, TextChange change)
    {
        if (string.IsNullOrEmpty(change.Old))
            return -1;

        int position = -1;
        for (int i = 0; i <= change.Skipped; i++)
        {
            position = text.IndexOf(change.Old, position + 1, StringComparison.Ordinal);
            if (position < 0)
                break;
        }

        return position;
    }

    [GeneratedRegex(@"\{[^}]*\}|[\p{L}\p{Nd}]+|\s+|.", RegexOptions.Singleline)]
    private static partial Regex Pieces();

    /// <summary>As few words as possible that make the one text out of the other</summary>
    public static TextChanges Between(string original, string corrected)
    {
        ArgumentException.ThrowIfNullOrEmpty(original);
        ArgumentNullException.ThrowIfNull(corrected);
        var a = Pieces().Matches(original).Select(x => x.Value).ToArray();
        var b = Pieces().Matches(corrected).Select(x => x.Value).ToArray();
        var places = new List<(int From, int To, int NewFrom, int NewTo)>();
        void Add(int from, int to, int newFrom, int newTo)
        {
            // Only a space between two of them: that is one change. The same when they touch each other
            if (places.Count > 0 && (from <= places[^1].To || a[places[^1].To..from].All(string.IsNullOrWhiteSpace)))
            {
                var last = places[^1];
                places[^1] = (last.From, Math.Max(last.To, to), last.NewFrom, Math.Max(last.NewTo, newTo));
            }
            else places.Add((from, to, newFrom, newTo));
        }

        foreach (var (from, to, newFrom, newTo) in FindDifferences(a, b))
        {
            if (from < to) Add(from, to, newFrom, newTo);
            else if (from > 0) Add(from - 1, to, newFrom - 1, newTo); // Something new has to hold on to its neighbour
            else Add(from, to + 1, newFrom, newTo + 1);
        }

        var changes = places.Select(x =>
        {
            var old = string.Concat(a[x.From..x.To]);
            int position = a[..x.From].Sum(y => y.Length);
            int skipped = 0;
            for (int i = original.IndexOf(old, StringComparison.Ordinal); i < position; i = original.IndexOf(old, i + 1, StringComparison.Ordinal))
                skipped++;
            return new TextChange(old, string.Concat(b[x.NewFrom..x.NewTo]), skipped);
        }).ToList();

        var result = new TextChanges(CheckSumOf(original), changes);
        return result.Apply(original) == corrected ? result : throw new InvalidOperationException($"The changes don't lead from \"{original}\" to \"{corrected}\"");
    }

    /// <summary>Everything that is not part of the longest common row</summary>
    static IEnumerable<(int From, int To, int NewFrom, int NewTo)> FindDifferences(string[] a, string[] b)
    {
        var common = new int[a.Length + 1, b.Length + 1]; // From here to the end
        for (int i = a.Length - 1; i >= 0; i--)
            for (int j = b.Length - 1; j >= 0; j--)
                common[i, j] = a[i] == b[j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);

        int x = 0, y = 0;
        while (x < a.Length || y < b.Length)
        {
            var (from, newFrom) = (x, y);
            while (x < a.Length && y < b.Length && a[x] == b[y]) (x, y) = (x + 1, y + 1);
            if (x > from)
                continue;

            while (x < a.Length || y < b.Length)
            {
                if (x < a.Length && y < b.Length && a[x] == b[y]) break;
                if (y >= b.Length || x < a.Length && common[x + 1, y] >= common[x, y + 1]) x++;
                else y++;
            }

            yield return (from, x, newFrom, y);
        }
    }

    sealed class Converter : JsonConverter<TextChanges>
    {
        public override TextChanges Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            var parts = document.RootElement.EnumerateArray().ToList();
            if (parts.Count == 0)
                throw new JsonException("The check sum is missing");

            return new TextChanges(parts[0].GetString(), parts.Skip(1).Select(x => x.GetArrayLength() is 2 or 3
                ? new TextChange(x[0].GetString(), x[1].GetString(), x.GetArrayLength() == 3 ? x[2].GetInt32() : 0)
                : throw new JsonException("A change consists of the old words, the new ones and perhaps a number")).ToList());
        }

        public override void Write(Utf8JsonWriter writer, TextChanges value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(value.CheckSum);
            foreach (var change in value.Changes)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(change.Old);
                writer.WriteStringValue(change.New);
                if (change.Skipped > 0)
                    writer.WriteNumberValue(change.Skipped);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
        }
    }
}
