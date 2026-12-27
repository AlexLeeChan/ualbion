using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Text;

namespace UAlbion.Tools.Translation;

/// <summary>
/// All texts as the game gets them, whatever the files of the translator say: every set of every talk and map, the names on the sheets, the
/// single texts. The same in two languages shows what isn't translated.
/// </summary>
public static class LoadedTexts
{
    public static Dictionary<string, string> Load(IAssetManager assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        var result = new Dictionary<string, string>();
        foreach (var (type, name) in new[] { (AssetType.EventText, "talk"), (AssetType.MapText, "map") })
        {
            foreach (var id in All(type))
            {
                var set = assets.LoadStringSet(new StringSetId(type, id.Id), null);
                for (int i = 0; i < (set?.Count ?? 0); i++)
                    result[$"{name}.{id.Id}.{i}"] = assets.LoadStringSafe(new StringId(new StringSetId(type, id.Id), (ushort)i));
            }
        }

        foreach (var type in new[] { AssetType.PartySheet, AssetType.NpcSheet, AssetType.MonsterSheet })
            foreach (var id in All(type))
                if (assets.LoadSheet(id) is { } sheet)
                    result[$"name.{type}.{id.Id}"] = assets.LoadCharacterName(sheet);

        foreach (var (type, name) in new[] { (AssetType.Text, "system"), (AssetType.ItemName, "item"), (AssetType.Word, "word") })
            foreach (var id in All(type).Where(x => !x.IsNone))
                result[$"{name}.{id.Id}"] = assets.LoadStringSafe((TextId)id);

        foreach (var id in Enum.GetValues<Base.UAlbionString>())
            result[$"ui.{(int)id}"] = assets.LoadStringSafe((TextId)AssetId.From(id));

        return result;
    }

    /// <summary>What says the same in both and has something to read</summary>
    public static IEnumerable<string> FindSame(IReadOnlyDictionary<string, string> original, IReadOnlyDictionary<string, string> translation)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(translation);
        return original
            .Where(x => x.Value != null && GameTexts.Plain(x.Value).Any(char.IsLetter) && translation.GetValueOrDefault(x.Key) == x.Value)
            .Select(x => x.Key);
    }

    static IEnumerable<AssetId> All(AssetType type) => AssetMapping.Global.EnumerateAssetsOfType(type).OrderBy(x => x.Id);
}
