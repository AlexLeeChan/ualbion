using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace UAlbion.Tools.Translation;

/// <summary>One text with everything somebody needs to translate it. Several keys have the same text and the same translation.</summary>
public class TranslationBlock
{
    public List<string> Keys { get; init; } = [];
    public List<string> Context { get; init; } = [];
    public string Original { get; set; } = "";
    public string Translation { get; set; } = "";
    public List<string> Notes { get; init; } = [];
}

/// <summary>
/// A file for people and simple editors, with one block per text:
/// <code>
/// [map.300.63 map.301.7]
/// ? who says it and where, for information only
/// EN "Hello!"
/// CZ „Ahoj!“
/// ! a note of the translator
/// </code>
/// A text is always one line, whatever is in it. Lines with # and empty ones don't matter.
/// </summary>
public static class TranslationFile
{
    const string OriginalPrefix = "EN ";
    const string TranslationPrefix = "CZ ";

    static string Escape(string s) => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
    static string Unescape(string s)
    {
        if (!s.Contains('\\', StringComparison.Ordinal))
            return s;

        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 == s.Length)
                sb.Append(s[i]);
            else
                sb.Append(s[++i] switch { 'n' => '\n', 'r' => '\r', var c => c });
        }

        return sb.ToString();
    }

    public static List<TranslationBlock> Parse(IEnumerable<string> lines, string name)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var result = new List<TranslationBlock>();
        var known = new HashSet<string>();
        TranslationBlock block = null;
        int number = 0;
        foreach (var line in lines)
        {
            number++;
            if (string.IsNullOrWhiteSpace(line) || line[0] == '#')
                continue;

            if (line[0] == '[')
            {
                int end = line.IndexOf(']', StringComparison.Ordinal);
                var keys = end < 0 ? [] : line[1..end].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (keys.Length == 0)
                    throw new FormatException($"{name}({number}): \"[key]\" expected: {line}");

                foreach (var key in keys)
                    if (!known.Add(key))
                        throw new FormatException($"{name}({number}): {key} is there twice");

                result.Add(block = new TranslationBlock { Keys = [.. keys] });
            }
            else if (block == null) throw new FormatException($"{name}({number}): a text without a key: {line}");
            else if (Is(line, OriginalPrefix)) block.Original = Unescape(Rest(line, OriginalPrefix));
            else if (Is(line, TranslationPrefix)) block.Translation = Unescape(Rest(line, TranslationPrefix));
            else if (line[0] == '?') block.Context.Add(line[1..].Trim());
            else if (line[0] == '!') block.Notes.Add(line[1..].Trim());
            else throw new FormatException($"{name}({number}): starts with none of EN, CZ, ?, !, # and [: {line}"); // E.g. a line break in the middle of a text
        }

        return result;

        // Editors like to remove the space of an empty text
        static bool Is(string line, string prefix) => line.StartsWith(prefix, StringComparison.Ordinal) || line == prefix.Trim();
        static string Rest(string line, string prefix) => line.Length < prefix.Length ? "" : line[prefix.Length..];
    }

    public static List<TranslationBlock> Load(string path) => Parse(File.ReadLines(path), Path.GetFileName(path));

    public static void Write(TextWriter w, IEnumerable<string> header, IEnumerable<TranslationBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(w);
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(blocks);
        foreach (var line in header)
            w.WriteLine("# " + line);

        foreach (var block in blocks)
        {
            w.WriteLine();
            w.WriteLine($"[{string.Join(' ', block.Keys)}]");
            foreach (var line in block.Context)
                w.WriteLine("? " + line);
            w.WriteLine(OriginalPrefix + Escape(block.Original));
            w.WriteLine(TranslationPrefix + Escape(block.Translation));
            foreach (var line in block.Notes)
                w.WriteLine("! " + line);
        }
    }

    public static void Save(string path, IEnumerable<string> header, IEnumerable<TranslationBlock> blocks)
    {
        var temporary = path + ".new"; // Nobody's work gets lost if this fails half way
        using (var w = new StreamWriter(temporary, false, new UTF8Encoding(true)))
            Write(w, header, blocks);
        File.Move(temporary, path, true);
    }

    /// <summary>
    /// The texts of the game with the translations that are there already. A translation belongs to a key, so it survives when texts
    /// are put together in another way. Texts that were different when they were translated get a note.
    /// </summary>
    public static List<TranslationBlock> Merge(IEnumerable<GameText> texts, IEnumerable<TranslationBlock> existing)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(existing);
        var old = existing.SelectMany(x => x.Keys, (block, key) => (key, block)).ToDictionary(x => x.key, x => x.block);
        var result = new List<TranslationBlock>();
        var lookup = new Dictionary<(string, string), TranslationBlock>();
        foreach (var text in texts)
        {
            old.TryGetValue(text.Key, out var before);
            var translation = before?.Translation ?? "";
            if (!lookup.TryGetValue((text.Original, translation), out var block))
            {
                lookup[(text.Original, translation)] = block = new TranslationBlock { Original = text.Original, Translation = translation };
                result.Add(block);
            }

            block.Keys.Add(text.Key);
            block.Context.AddRange(text.Context.Where(x => !block.Context.Contains(x)));
            if (before == null)
                continue;

            block.Notes.AddRange(before.Notes.Where(x => !block.Notes.Contains(x)));
            var note = $"was translated from: {before.Original}";
            if (before.Original != text.Original && translation.Length > 0 && !block.Notes.Contains(note))
                block.Notes.Add(note);
        }

        return result;
    }
}
