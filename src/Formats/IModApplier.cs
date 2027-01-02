using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Config.Properties;
using UAlbion.Formats.Assets.HdVideo;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;

namespace UAlbion.Formats;

public interface IModApplier : IComponent
{
    IReadOnlyDictionary<string, LanguageConfig> Languages { get; }
    IEnumerable<string> ShaderPaths { get; }

    /// <summary>The languages whose texts are really there</summary>
    IEnumerable<LanguageConfig> AvailableLanguages { get; }

    /// <summary>The language of the original game that somebody has translated, or the language itself if the original has it</summary>
    string GetOriginalLanguage(string language);

    /// <summary>The language that everything else falls back to. What saved games count doesn't depend on the current one</summary>
    string GetBaseLanguage(string language);

    void LoadMods(AssetMapping mapping, IPathResolver pathResolver, IReadOnlyList<string> mods);
    SavedGame LoadSavedGame(string path);
    AssetNode GetAssetInfo(AssetId key, string language = null);
    /// <summary>
    /// A property of an asset, taken from the highest mod that sets it. A mod that only replaces
    /// a picture does not have to repeat what the original asset says about it (e.g. its palette).
    /// </summary>
    T GetAssetProperty<T>(AssetId id, IAssetProperty<T> assetProperty);

    /// <summary>Is there any mod with HD pictures?</summary>
    bool HasHd { get; }
    /// <summary>Are its pictures shown?</summary>
    bool IsHd { get; }
    /// <summary>Has one of them another picture, or other tiles, for this? Reads their lists if nobody has done so yet</summary>
    bool IsInHd(AssetId id);

    /// <summary>Reads what the other pictures would be, beside the game. Nothing changes by that. Whatever can't be read is missing in the result</summary>
    /// <param name="isQuiet">Nobody waits for them</param>
    /// <param name="afterwards">What the thread that has read a picture does with it at once</param>
    Task<IReadOnlyDictionary<AssetId, AssetLoadResult>> ReadPictures(bool isHd, IEnumerable<AssetId> ids, bool isQuiet, CancellationToken token, Action<AssetLoadResult> afterwards = null);

    /// <summary>From now on the others are found. Whoever holds a picture has to be told, see PicturesChangedEvent</summary>
    void SwitchHd(bool isHd);

    /// <summary>Of one of the two sets. Null if it hasn't been read yet</summary>
    AssetLoadResult GetPicture(AssetId id, bool isHd);
    void AddPicture(AssetLoadResult picture, bool isHd);
    void ForgetPicture(AssetId id, bool isHd);
    /// <summary>All that is left of the set that isn't shown</summary>
    void ForgetOthers();

    /// <summary>Has an HD picture been damaged, or couldn't it be read for a moment, since the last call of <see cref="TryDamagedAgain"/>? That of the original stands in for it</summary>
    bool HasDamaged { get; }

    /// <summary>Those are forgotten, so whoever needs one of them next reads it again. Told is each of them only once</summary>
    IReadOnlyCollection<AssetId> TryDamagedAgain();

    /// <summary>
    /// The HD pictures of a film or an animation, whether HD is shown or not. Null if there are none, or only those of another edition. Whoever gets it has to dispose of it
    /// </summary>
    /// <param name="digest">SHA-256 of the original that is shown</param>
    HdVideoFile OpenHdVideo(VideoId id, ReadOnlySpan<byte> digest);

    /// <summary>Something turned out to be wrong with it while it was shown. Told once for each of them</summary>
    void NoteDamagedVideo(VideoId id, string fault);

    /// <summary>Without HD, for rules that count on the pixels of the original. Not kept</summary>
    object LoadOriginal(AssetId id);

    object LoadAsset(AssetId id, string language = null);
    object LoadAssetCached(AssetId id, string language = null);
    string LoadAssetAnnotated(AssetId id, string language = null);

    AssetLoadResult LoadAssetAndNode(AssetId assetId, string language = null);
    void SaveAssets(AssetConversionOptions options);
}
