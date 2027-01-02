using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Config.Properties;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Save;

namespace UAlbion.Game.Tests;

public class MockModApplier : ServiceComponent<IModApplier>, IModApplier
{
    readonly Dictionary<AssetId, object> _assets = [];
    readonly Dictionary<AssetId, AssetNode> _infos = [];

    public void LoadMods(AssetMapping mapping, IPathResolver pathResolver, IReadOnlyList<string> mods) { }
    public AssetNode GetAssetInfo(AssetId id, string language) => _infos[id];
    public T GetAssetProperty<T>(AssetId id, IAssetProperty<T> assetProperty) => _infos[id].GetProperty(assetProperty);
    public object LoadAsset(AssetId id, string language) => _assets[id];
    public object LoadAssetCached(AssetId id, string language) => _assets[id];
    public string LoadAssetAnnotated(AssetId id, string language) => throw new NotImplementedException();
    public AssetLoadResult LoadAssetAndNode(AssetId assetId, string language = null)
    {
        var asset = LoadAsset(assetId, language);
        var node = GetAssetInfo(assetId, language);
        return new AssetLoadResult(assetId, asset, node);
    }

    public SavedGame LoadSavedGame(string path) => throw new NotImplementedException();
    public IReadOnlyDictionary<string, LanguageConfig> Languages { get; } 
        = new ReadOnlyDictionary<string, LanguageConfig>(
            new Dictionary<string, LanguageConfig>());

    public IEnumerable<string> ShaderPaths => Array.Empty<string>();
    public IEnumerable<LanguageConfig> AvailableLanguages => [];
    public string GetOriginalLanguage(string language) => language;
    public string GetBaseLanguage(string language) => language;
    public void SaveAssets(AssetConversionOptions options) => throw new NotImplementedException();

    public bool HasHd => false;
    public bool IsHd => false;
    public bool IsInHd(AssetId id) => false;
    public System.Threading.Tasks.Task<IReadOnlyDictionary<AssetId, AssetLoadResult>> ReadPictures(bool isHd, IEnumerable<AssetId> ids, bool isQuiet, System.Threading.CancellationToken token, System.Action<AssetLoadResult> afterwards = null) => throw new NotImplementedException();
    public void SwitchHd(bool isHd) { }
    public AssetLoadResult GetPicture(AssetId id, bool isHd) => null;
    public void AddPicture(AssetLoadResult picture, bool isHd) { }
    public void ForgetPicture(AssetId id, bool isHd) { }
    public void ForgetOthers() { }
    public bool HasDamaged => false;
    public IReadOnlyCollection<AssetId> TryDamagedAgain() => [];
    public UAlbion.Formats.Assets.HdVideo.HdVideoFile OpenHdVideo(UAlbion.Formats.Ids.VideoId id, ReadOnlySpan<byte> digest) => HdVideo?.Invoke(id, digest.ToArray());
    public Func<UAlbion.Formats.Ids.VideoId, byte[], UAlbion.Formats.Assets.HdVideo.HdVideoFile> HdVideo { get; init; }
    public List<string> Faults { get; } = [];
    public void NoteDamagedVideo(UAlbion.Formats.Ids.VideoId id, string fault) => Faults.Add(fault);
    public object LoadOriginal(AssetId id) => _assets[id];

    public MockModApplier Add(AssetId id, object asset)
    {
        _assets[id] = asset;
        return this;
    }

    public MockModApplier AddInfo(AssetId id, AssetNode asset)
    {
        _infos[id] = asset;
        return this;
    }
}
