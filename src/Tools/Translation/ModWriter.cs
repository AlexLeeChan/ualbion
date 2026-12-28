using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using UAlbion.Formats;

namespace UAlbion.Tools.Translation;

/// <summary>Turns the translated blocks into the files that the mod of a language loads, see mods/Czech/assets.json</summary>
public static class ModWriter
{
    static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="blocks">The texts</param>
    /// <param name="areCorrections">
    /// For mods/English: only the changed words are written, not the texts of the game. The words of the conversations get a file of their own, they don't replace the
    /// published ones
    /// </param>
    /// <returns>Texts by file and number, either a string or <see cref="TextChanges"/></returns>
    public static SortedDictionary<string, SortedDictionary<string, object>> Build(IEnumerable<TranslationBlock> blocks, bool areCorrections = false)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var files = new SortedDictionary<string, SortedDictionary<string, object>>(StringComparer.Ordinal);
        void Put(string file, string key, object text)
        {
            if (!files.TryGetValue(file, out var texts))
                files[file] = texts = new SortedDictionary<string, object>(Comparer<string>.Create((x, y) => x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y)));
            texts.Add(key, text);
        }

        foreach (var block in blocks.Where(x => !string.IsNullOrWhiteSpace(x.Translation)))
        {
            object Text() => areCorrections ? TextChanges.Between(block.Original, block.Translation) : block.Translation;
            foreach (var key in block.Keys)
            {
                var parts = key.Split('.');
                int Number(int index) => int.Parse(parts[index], CultureInfo.InvariantCulture);
                switch (parts[0])
                {
                    case "system": Put("system.json", parts[1], Text()); break;
                    case "ui": Put("ualbion.json", parts[1], Text()); break;
                    case "item": Put("items.json", (Number(1) - 1).ToString(CultureInfo.InvariantCulture), Text()); break; // The set begins with the first item
                    case "word" when areCorrections: Put("word_corrections.json", parts[1], block.Translation); break;
                    case "word":
                        Put($"words{Number(1) / 500 + 1}.json", parts[1], Checker.MainForm(block.Translation));
                        if (block.Translation.Contains('|', StringComparison.Ordinal))
                            Put("word_forms.json", parts[1], string.Join('|', block.Translation.Split('|')[1..].Select(x => x.Trim())));
                        break;
                    case "name": Put("names.json", $"{parts[1]}.{parts[2]}", block.Translation); break;
                    case "map": Put($"MapText/{Number(1):D3}.json", parts[2], Text()); break;
                    case "talk": Put($"EventText/{Number(1):D3}.json", parts[2], Text()); break;
                    default: throw new FormatException($"Nobody knows what {key} is");
                }
            }
        }

        return files;
    }

    /// <summary>One line for each text</summary>
    public static string Serialize(IEnumerable<KeyValuePair<string, object>> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        return "{\n" + string.Join(",\n", texts.Select(x => $"  {JsonSerializer.Serialize(x.Key, Options)}: {JsonSerializer.Serialize(x.Value, Options)}")) + "\n}\n";
    }

    /// <summary>Replaces the texts of a mod. Other files in its folder are left alone</summary>
    public static void Write(string folder, IReadOnlyDictionary<string, SortedDictionary<string, object>> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (var sub in new[] { "", "MapText", "EventText" }.Select(x => Path.Combine(folder, x)).Where(Directory.Exists))
            foreach (var old in Directory.GetFiles(sub, "*.json"))
                if (!files.ContainsKey(Path.GetRelativePath(folder, old).Replace('\\', '/')))
                    File.Delete(old); // From a former import

        foreach (var (file, texts) in files)
        {
            var path = Path.Combine(folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Serialize(texts));
        }
    }
}
