using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Config.Properties;
using UAlbion.Formats.Assets.Save;

namespace UAlbion.Formats;

public interface IModApplier : IComponent
{
    IReadOnlyDictionary<string, LanguageConfig> Languages { get; }
    IEnumerable<string> ShaderPaths { get; }

    void LoadMods(AssetMapping mapping, IPathResolver pathResolver, IReadOnlyList<string> mods);
    SavedGame LoadSavedGame(string path);
    AssetNode GetAssetInfo(AssetId key, string language = null);
    /// <summary>
    /// A property of an asset, taken from the highest mod that sets it. A mod that only replaces
    /// a picture does not have to repeat what the original asset says about it (e.g. its palette).
    /// </summary>
    T GetAssetProperty<T>(AssetId id, IAssetProperty<T> assetProperty);

    object LoadAsset(AssetId id, string language = null);
    object LoadAssetCached(AssetId id, string language = null);
    string LoadAssetAnnotated(AssetId id, string language = null);

    AssetLoadResult LoadAssetAndNode(AssetId assetId, string language = null);
    void SaveAssets(AssetConversionOptions options);
}
