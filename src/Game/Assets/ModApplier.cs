using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Api;
using UAlbion.Config;
using UAlbion.Config.Properties;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.HdVideo;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;

#if DEBUG
using System.Text;
using static System.FormattableString;
#endif

namespace UAlbion.Game.Assets;

public class ModApplier : GameComponent, IModApplier
{
    readonly AssetCache _assetCache = new();
    readonly ModLoader _mods = new();
    readonly HashSet<AssetId> _withLanguages = []; // Of what has been loaded, whatever some mod has for a language
    IAssetLocator _assetLocator;

    public ModApplier()
    {
        AttachChild(_mods);
        AttachChild(_assetCache);
        On<EngineUpdateEvent>(_ => TellFaults());
        On<SetLanguageEvent>(_ => // The settings have handled it already
        {
            // TODO: Different languages could have different sub-id ranges in their
            // container files, so we should really be invalidating / rebuilding the whole asset config too.
            HashSet<AssetId> others;
            lock (_withLanguages)
                others = [.. _withLanguages];
            Raise(new ReloadTextsEvent(others)); // The other pictures can stay
            Raise(new LanguageChangedEvent());
        });
    }

    public IReadOnlyDictionary<string, LanguageConfig> Languages => _mods.Languages;

    /// <summary>
    /// Whether the languages of the original help each other out. Whoever wants to know or copy what the files of one of them really
    /// have doesn't want that.
    /// </summary>
    public bool FillsGaps { get; init; } = true;

    public IEnumerable<LanguageConfig> AvailableLanguages => Languages.Values.Where(HasTexts).OrderBy(x => x.ShortName, StringComparer.Ordinal);

    // Without the texts of another language, which would be there for every translation
    bool HasTexts(LanguageConfig language) =>
        LoadAssetInternal(AssetId.From(Base.Special.SystemStrings), language.Id, null, false) is { Asset: IStringSet { Count: > 0 } } texts
        && (!language.IsOriginal || texts.Node != null); // What this program adds to an original isn't the original

    bool IsOriginal(string language) => Languages.TryGetValue(language ?? "", out var config) && config.IsOriginal;

    // The mod with the language of the settings may be gone
    string GetFallback(string language)
    {
        var fallback = Languages.TryGetValue(language ?? "", out var config) ? config.Fallback : Base.Language.English;
        return string.Equals(fallback, language, StringComparison.OrdinalIgnoreCase) || !FillsGaps && IsOriginal(language) ? null : fallback;
    }

    public string GetOriginalLanguage(string language)
    {
        for (int i = 0; i < Languages.Count && !IsOriginal(language) && GetFallback(language) is { } fallback; i++) // Two could be the fallback of each other
            language = fallback;
        return language;
    }

    public string GetBaseLanguage(string language)
    {
        for (int i = 0; i < Languages.Count && GetFallback(language) is { } fallback; i++)
            language = fallback;
        return language;
    }

    protected override void Subscribed()
    {
        _assetLocator ??= Resolve<IAssetLocator>();
        Exchange.Register<IModApplier>(this);
    }

    public IEnumerable<string> ShaderPaths =>
        _mods.ModsInReverseDependencyOrder
            .Where(x => !string.IsNullOrEmpty(x.ModConfig.ShaderPath))
            .Select(mod => mod.ModContext.Disk.ToAbsolutePath(mod.ShaderPath));


    public void LoadMods(AssetMapping mapping, IPathResolver pathResolver, IReadOnlyList<string> mods) 
    {
        _mods.LoadMods(mapping, pathResolver, mods);
        _hdMods = _mods.ModsInReverseDependencyOrder.Where(x => x.IsHd).ToArray();
        _originalMods = _mods.ModsInReverseDependencyOrder.Where(x => !x.IsHd).ToArray();
        IsHd = HasHd;
    }

    ModInfo[] _hdMods = [];
    ModInfo[] _originalMods = [];
    readonly HashSet<AssetId> _damaged = []; // HD pictures that the original one stands in for, all that have been told
    readonly HashSet<AssetId> _damagedNow = []; // Those that nobody has tried again yet
    readonly ConcurrentQueue<string> _faults = new();
    readonly HashSet<AssetId> _ofOthers = []; // HD films that don't belong to the originals in use, all that have been told
    IReadOnlyList<ModInfo> Mods(bool isHd) => isHd || !HasHd ? _mods.ModsInReverseDependencyOrder : _originalMods;

    public bool HasHd => _hdMods.Length > 0;
    public bool IsHd { get; private set; }
    /// <summary>Those of a film are no other film: it is always the original that runs, with its sound and its times. See <see cref="OpenHdVideo"/></summary>
    static bool IsOnlyPictures(ModInfo mod, AssetId id) => mod.IsHd && id.Type == AssetType.Video;
    public bool IsInHd(AssetId id) => id.Type != AssetType.Video && _hdMods.Any(x => x.AssetConfig.GetAssetInfo(id).Any());

    public Task<IReadOnlyDictionary<AssetId, AssetLoadResult>> ReadPictures(bool isHd, IEnumerable<AssetId> ids, bool isQuiet, CancellationToken token, Action<AssetLoadResult> afterwards = null)
    {
        var wanted = ids.ToList();
        return Task.Run(IReadOnlyDictionary<AssetId, AssetLoadResult> () =>
        {
            // Enough to be five times as quick as one after the other, and the game has the rest
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, isQuiet ? 4 : 8), CancellationToken = token };
            var result = new ConcurrentDictionary<AssetId, AssetLoadResult>();
            Parallel.ForEach(wanted.Where(IsInHd).Distinct(), options, id => QuietWork.Do(isQuiet, () =>
            {
                if (isQuiet) QuietWork.WaitWhilePaused(token);
                try
                {
                    if (LoadAssetInternal(id, null, isHd: isHd) is { Asset: not null and not Exception } picture)
                    {
                        result[id] = picture;
                        afterwards?.Invoke(picture);
                    }
                }
                catch (Exception e) when (!CoreUtil.IsCriticalException(e)) { } // Whoever needs it tries again, and tells what is wrong
            }));
            return result;
        }, token);
    }

    public void SwitchHd(bool isHd)
    {
        isHd &= HasHd;
        if (isHd == IsHd)
            return;

        if (_assetCache.HasAny) // At the start there is nothing yet, and then not even the lists of them are read
            _assetCache.Exchange(IsInHd);
        IsHd = isHd;
        TellFaults();
    }

    public AssetLoadResult GetPicture(AssetId id, bool isHd) => isHd == IsHd ? GetCached(id, null) : _assetCache.GetOther(id);
    public void ForgetPicture(AssetId id, bool isHd) => _assetCache.Remove(id, isHd != IsHd);
    public void ForgetOthers() => _assetCache.ClearOthers();
    public bool HasDamaged { get { lock (_damaged) return _damagedNow.Count > 0; } }
    public IReadOnlyCollection<AssetId> TryDamagedAgain()
    {
        AssetId[] ids;
        lock (_damaged)
        {
            ids = [.. _damagedNow];
            _damagedNow.Clear();
        }

        foreach (var id in ids)
            ForgetPicture(id, true);
        return ids;
    }
    public void AddPicture(AssetLoadResult picture, bool isHd)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (isHd == IsHd) _assetCache.Add(picture, null);
        else _assetCache.AddOther(picture);
    }

    public object LoadOriginal(AssetId id) => LoadAssetInternal(id, null, isHd: false) is { Asset: not Exception } result ? result.Asset : null;

    public AssetNode GetAssetInfo(AssetId key, string language = null)
    {
        foreach (var mod in Mods(IsHd))
        {
            if (IsOnlyPictures(mod, key))
                continue;

            var assetNodes = mod.AssetConfig.GetAssetInfo(key);
            foreach(var node in assetNodes)
            {
                if (language == null)
                    return node;

                var assetLanguage = node.GetProperty(AssetProps.Language);
                if (assetLanguage == null)
                    return node;

                if (string.Equals(assetLanguage, language, StringComparison.OrdinalIgnoreCase))
                    return node;
            }
        }

        return null;
    }

    public T GetAssetProperty<T>(AssetId id, IAssetProperty<T> assetProperty)
    {
        ArgumentNullException.ThrowIfNull(assetProperty);
        foreach (var mod in Mods(IsHd).Where(x => !IsOnlyPictures(x, id)))
            foreach (var node in mod.AssetConfig.GetAssetInfo(id))
                if (node.TryGetProperty(assetProperty, out var value))
                    return value;

        return assetProperty.DefaultValue;
    }

    public object LoadAsset(AssetId id, string language = null)
    {
        try
        {
            var result = LoadAssetInternal(id, language);
            return result?.Asset is Exception ? null : result?.Asset;
        }
        catch (Exception e)
        {
            if (CoreUtil.IsCriticalException(e))
                throw;

            Error($"Could not load asset {id}: {e}");
            return null;
        }
    }

    public AssetLoadResult LoadAssetAndNode(AssetId assetId, string language = null)
    {
        try
        {
            var result = LoadAssetInternal(assetId, language);
            return result.Asset is Exception ? null : result;
        }
        catch (Exception e)
        {
            if (CoreUtil.IsCriticalException(e))
                throw;

            Error($"Could not load asset {assetId}: {e}");
            return null;
        }
    }

    public string LoadAssetAnnotated(AssetId id, string language = null)
    {
        using var ms = new MemoryStream();
        using var annotationWriter = new StreamWriter(ms);
        LoadAssetInternal(id, language, annotationWriter);
        annotationWriter.Flush();

        ms.Position = 0;
        using var reader = new StreamReader(ms, null, true, -1, true);
        return reader.ReadToEnd();
    }

    public object LoadAssetCached(AssetId id, string language = null)
    {
        var result = GetCached(id, language);
        if (result != null)
            return result.Asset;

        try
        {
            result = LoadAssetInternal(id, language);
            _assetCache.Add(id, language, result?.Asset ?? new AssetNotFoundException($"Could not load asset for {id}"), result?.Node);
            return result?.Asset is Exception ? null : result?.Asset;
        }
        catch (Exception e)
        {
            if (CoreUtil.IsCriticalException(e))
                throw;

            Error($"Could not load asset {id}: {e}");
            _assetCache.Add(id, language, e, null);
            return null;
        }
    }

    AssetLoadResult GetCached(AssetId assetId, string language)
    {
        var loadResult = _assetCache.Get(assetId, language);
        return loadResult?.Asset is null or Exception 
            ? null // If it failed to load once then stop trying (at least until an asset:reload / cycle)
            : loadResult;
    }

    AssetLoadResult LoadAssetInternal(AssetId id, string language, TextWriter annotationWriter = null, bool useFallback = true, bool? isHd = null)
    {
        if (id.IsNone)
            return null;

        if (id.Type == AssetType.MetaFont)
            return LoadMetaFont(id);

        object asset = null;
        AssetNode loadedNode = null;
        Stack<(IPatch Patch, string Language)> patches = null; // Create the stack lazily, as most assets won't have any patches.
        language ??= ReadVar(V.User.Gameplay.Language);

        bool hd = isHd ?? IsHd;

        // What isn't there in the language is looked for in the next one
        var found = language;
        for (int i = 0; !FindAsset(id, found, found != language, hd, annotationWriter, ref asset, ref loadedNode, ref patches); i++)
        {
            found = useFallback && i < Languages.Count ? GetFallback(found) : null; // Two languages could be the fallback of each other
            if (found == null)
                break;
        }

        // Whoever corrects a language of the original doesn't want to do all of its texts
        bool IsTranslation(IPatch patch, string of) => patch is TextPatch && !IsOriginal(of) && string.Equals(of, language, StringComparison.OrdinalIgnoreCase);
        bool isTranslated = patches?.Any(x => IsTranslation(x.Patch, x.Language)) == true;
        while (patches is { Count: > 0 })
        {
            var (patch, languageOfPatch) = patches.Pop();
            if (IsTranslation(patch, languageOfPatch) && ((TextPatch)patch).GetMissing(asset) is { Count: > 0 } missing)
                Info($"[Language] {id}: {missing.Count} texts are not translated to {language}: {TextPatch.DescribeNumbers(missing)}");

            if (patch is TextPatch texts)
            {
                asset = texts.Apply(asset, out var unfit);
                if (unfit.Count > 0)
                    Info($"[Language] {id}: {unfit.Count} texts are not corrected, as they are others than in the edition that was corrected: {TextPatch.DescribeNumbers(unfit)}");
            }
            else
            {
                using (LoadTimes.Of("painting"))
                    asset = patch.Apply(asset);
            }
        }

        // The editions of the original don't have all the same texts. A set of another edition is complete, but a few texts of it can be missing
        if (useFallback
            && string.Equals(found, language, StringComparison.OrdinalIgnoreCase)
            && asset is IStringSet { Count: > 0 }
            && GetFallback(language) is { } other
            && LoadAssetInternal(id, other)?.Asset is IStringSet { Count: > 0 } rest)
        {
            asset = FillGaps(id, language, asset, rest);
        }

        if (!isTranslated && found != null && found != language && asset is IStringSet { Count: > 0 })
            Info($"[Language] {id}: nothing is translated to {language}, the texts are in {found}");

        return new AssetLoadResult(id, asset, loadedNode);
    }

    object FillGaps(AssetId id, string language, object asset, IStringSet rest)
    {
        var own = TextPatch.FromSet(asset);
        var missing = own.GetMissing(rest);
        if (missing.Count == 0)
            return asset;

        Info($"[Language] {id}: {missing.Count} texts are not there in {language}: {TextPatch.DescribeNumbers(missing)}");
        return own.Apply(rest);
    }

    /// <summary>Once for each of them. Perhaps this is not the thread of the game, so it isn't told yet</summary>
    void NoteDamaged(AssetId id, string fault)
    {
        lock (_damaged)
        {
            _damagedNow.Add(id);
            if (_damaged.Add(id))
                _faults.Enqueue($"The HD picture {id} {fault}, that of the original is shown instead");
        }
    }

    public HdVideoFile OpenHdVideo(VideoId id, ReadOnlySpan<byte> digest)
    {
        string fault = null, other = null;
        foreach (var mod in _hdMods)
        {
            foreach (var node in mod.AssetConfig.GetAssetInfo(id)) // One for each edition
            {
                HdVideoFile file = null;
                try
                {
                    var disk = mod.ModContext.Disk;
                    var path = Resolve<IPathResolver>().ResolvePath(node.Filename);
                    if (!disk.FileExists(path))
                    {
                        fault ??= $"({node.Filename}) is missing";
                        continue;
                    }

                    file = new HdVideoFile(disk.OpenRead(path));
                    if (file.Id != id.Id)
                        fault ??= $"({node.Filename}) is for number {file.Id}";
                    else if (file.Digest.AsSpan().SequenceEqual(digest))
                        return file;
                    else
                        other ??= node.Filename;
                }
                catch (Exception e) when (!CoreUtil.IsCriticalException(e))
                {
                    fault ??= $"({node.Filename}) can't be read: {e.Message}";
                }

                file?.Dispose();
            }
        }

        if (fault != null)
            NoteDamagedVideo(id, fault);
        else if (other != null && _ofOthers.Add(id)) // No fault, for example the films in German
            Info($"The HD film {(AssetId)id} ({other}) was made from another edition of the original. The pictures of the original are shown");
        return null;
    }

    public void NoteDamagedVideo(VideoId id, string fault)
    {
        lock (_damaged)
            if (_damaged.Add(id))
                _faults.Enqueue($"The HD film {(AssetId)id} {fault}. The pictures of the original are shown instead");
    }

    void TellFaults()
    {
        while (_faults.TryDequeue(out var fault))
            Error(fault);
    }

    /// <summary>A picture of which parts are missing would stop the game as soon as somebody asks for one of them</summary>
    string GetFault(AssetId id, object picture, string language)
    {
        // The other kind of tiles is counted in another way: it leaves out what is empty
        static int? partsOf(object x) => (x as Api.Visual.ITexture ?? (x as Formats.Assets.Maps.SimpleTileGraphics)?.Texture)?.Regions.Count;
        return partsOf(picture) is { } count && partsOf(LoadAssetInternal(id, language, isHd: false)?.Asset) is { } needed && count < needed
            ? $"has {count} of {needed} parts"
            : null;
    }

    // The scale of the pictures that the mods below this one have
    int GetScaleBelow(AssetId id, ModInfo mod, bool isHd) =>
        Math.Max(1, Mods(isHd)
            .SkipWhile(x => x != mod)
            .Skip(1)
            .SelectMany(x => x.AssetConfig.GetAssetInfo(id))
            .FirstOrDefault()?.GetProperty(AssetProps.LogicalScale) ?? 1);

    /// <param name="id">The asset</param>
    /// <param name="language">The language to look for</param>
    /// <param name="onlyLanguage">Only files of this language, the others have been tried before</param>
    /// <param name="isHd">With the mods that have HD pictures</param>
    /// <param name="annotationWriter">For descriptions of the format</param>
    /// <param name="asset">The asset, or the reason why there is none</param>
    /// <param name="loadedNode">Where it is from</param>
    /// <param name="patches">Changes that have to be applied to it, the last one first</param>
    /// <returns>Whether there is one</returns>
    bool FindAsset(AssetId id, string language, bool onlyLanguage, bool isHd, TextWriter annotationWriter, ref object asset, ref AssetNode loadedNode, ref Stack<(IPatch Patch, string Language)> patches)
    {
#if DEBUG
        var filesSearched = new List<string>();
        bool isOptional = false;
        var loaderWarnings = new StringBuilder();

        foreach (var mod in Mods(isHd))
        {
            if (IsOnlyPictures(mod, id))
                continue;

            filesSearched.Clear();
            bool anyFiles = false;
            var assetLocations = mod.AssetConfig.GetAssetInfo(id).ToArray();
#else
        foreach (var mod in Mods(isHd))
        {
            if (IsOnlyPictures(mod, id))
                continue;

            var assetLocations = mod.AssetConfig.GetAssetInfo(id);
#endif

            foreach (AssetNode node in assetLocations)
            {
#if DEBUG
                anyFiles = true;
#endif
                var assetLang = node.GetProperty(AssetProps.Language);
                if (assetLang != null)
                    lock (_withLanguages)
                        _withLanguages.Add(id);

                if (assetLang == null ? onlyLanguage : !string.Equals(assetLang, language, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (node.GetProperty(AssetProps.ForScale) is > 0 and var scale && scale != GetScaleBelow(id, mod, isHd))
                    continue;

                // A node of its own for every load: containers note there what they learn from the file names (e.g. the
                // palette). In the shared node that would be taken for a property of all the other assets of the range.
                var loadNode = new AssetNode(node);
                var context = new AssetLoadContext(id, loadNode, mod.ModContext, language);

                object modAsset;
                try
                {
#if DEBUG
                    modAsset = _assetLocator.LoadAsset(context, annotationWriter, filesSearched);
#else
                    modAsset = _assetLocator.LoadAsset(context, annotationWriter, null);
#endif
                }
                catch (Exception e) when (assetLang != null && (GetFallback(language) != null || node.GetProperty(AssetProps.Optional)) && !CoreUtil.IsCriticalException(e))
                {
                    // Nobody should lose more than the translation if its file is damaged. For English, which has nothing to fall back to, that is
                    // a correction of the published texts: the game can do without it, and the other languages need what is below
                    Error($"[Language] {id} (number {id.Id}) in {node.Filename} of {mod.Name} can't be read, {GetFallback(language) ?? "the published edition"} is shown instead: {e.Message}");
                    continue;
                }
                catch (Exception e) when (mod.IsHd && !CoreUtil.IsCriticalException(e))
                {
                    NoteDamaged(id, $"can't be read ({e.Message})");
                    continue;
                }

                if (mod.IsHd && GetFault(id, modAsset, language) is { } fault)
                {
                    NoteDamaged(id, fault);
                    continue;
                }

                if (modAsset is IPatch patch)
                {
                    patches ??= new Stack<(IPatch, string)>();
                    patches.Push((patch, language));
                }
                else if (modAsset is Exception)
                {
                    asset ??= modAsset;
                }
                else if (modAsset != null)
                {
                    var postProcessorType = node.PostProcessor;
                    if (postProcessorType != null)
                    {
                        var registry = Resolve<IAssetPostProcessorRegistry>();
                        var postProcessor = registry.GetPostProcessor(postProcessorType);
                        if (postProcessor != null)
                            modAsset = postProcessor.Process(modAsset, context);
                    }

                    asset = modAsset;
                    loadedNode = loadNode;
                    return true;
                }

#if DEBUG
                isOptional |= node.GetProperty(AssetProps.Optional);
#endif
            }

#if DEBUG
            if (!isOptional && asset == null && anyFiles && filesSearched is { Count: > 0 } && AssetMapping.Global.IsMapped(id))
            {
                loaderWarnings.AppendLine(Invariant($"Tried to load asset {id} from mod {mod.Name}"));
                loaderWarnings.AppendLine("  Files searched:");
                foreach (var node in assetLocations)
                {
                    var hash = string.IsNullOrEmpty(node.Sha256Hash) ? "" : $" (expected hash {node.Sha256Hash})";
                    loaderWarnings.AppendLine(Invariant($"    {node.Filename}{hash}"));
                }

                loaderWarnings.AppendLine("  Files found:");
                foreach (var path in filesSearched.Distinct())
                {
                    loaderWarnings.Append("    ");
                    loaderWarnings.AppendLine(path);
                }
            }
#endif
        }

#if DEBUG
        if (asset == null && patches == null && loaderWarnings.Length > 0 && GetFallback(language) == null)
            Warn(loaderWarnings.ToString());
#endif

        return false;
    }

    AssetLoadResult LoadMetaFont(AssetId id)
    {
        var metaId = (MetaFontId)id;
        var font = Assets.LoadFontDefinition(metaId.FontId);
        var metaFont = font.Build(metaId.FontId, metaId.InkId, Assets);
        return new AssetLoadResult(id, metaFont, null);
    }

    public SavedGame LoadSavedGame(string path)
    {
        var disk = Resolve<IFileSystem>();
        if (!disk.FileExists(path))
        {
            Error($"Could not find save game file \"{path}\"");
            return null;
        }

        // Deserialisation can throw on a corrupt / truncated / older-version save (e.g. a stale
        // quicksave left over from an earlier build). Fail soft — log and return null — instead of
        // letting the exception kill the process; LoadGame's null-guard then leaves state untouched.
        try
        {
            using var s = AlbionSerdes.CreateReader(disk.OpenRead(path));
            var spellManager = Resolve<ISpellManager>();
            return SavedGame.Serdes(null, AssetMapping.Global, s, spellManager);
        }
        catch (Exception ex)
        {
            Error($"Failed to load save game \"{path}\": {ex.Message}");
            return null;
        }
    }

    public void SaveAssets(AssetConversionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.LoaderFunc == null) throw new ArgumentException(nameof(options.LoaderFunc));
        if (options.FlushCacheFunc == null) throw new ArgumentException(nameof(options.FlushCacheFunc));

        var pathResolver = Resolve<IPathResolver>();
        var containerRegistry = Resolve<IContainerRegistry>();
        var writeDisk = Resolve<IFileSystem>();
        var target = _mods.ModsInReverseDependencyOrder[0];
        var filesWritten = new HashSet<string>();

        foreach (var rangeInfo in target.AssetConfig.Ranges.AllRanges)
        {
            if (options.AssetTypes != null && !options.AssetTypes.Contains(rangeInfo.Range.From.Type))
                continue;

            var assets = new Dictionary<string, List<(AssetLoadContext Context, ReadOnlyMemory<byte> Bytes)>>();
            foreach (var assetId in rangeInfo.Range)
            {
                if (!AssetMapping.Global.IsMapped(assetId)) continue;
                if (options.Ids != null && !options.Ids.Contains(assetId)) continue;
                options.FlushCacheFunc();

                var nodes = target.AssetConfig.GetAssetInfo(assetId);
                foreach (var node in nodes)
                {
                    var saveContext = new AssetLoadContext(assetId, node, target.ModContext);
                    ConvertAsset(options, saveContext, filesWritten, assets);
                }
            }

            foreach (var kvp in assets.OrderBy(x => x.Key))
            {
                var first = kvp.Value[0].Context;
                var path = pathResolver.ResolvePath(first.Filename);
                var writeContainer = containerRegistry.GetContainer(path, first.Node.Container, writeDisk);
                writeContainer.Write(path, kvp.Value, target.ModContext);
            }
        }

        Info("Finished saving assets");
    }

    void ConvertAsset(
        AssetConversionOptions options,
        AssetLoadContext saveContext,
        HashSet<string> filesWritten,
        Dictionary<string, List<(AssetLoadContext Context, ReadOnlyMemory<byte> Bytes)>> assets)
    {
        var filename = saveContext.Filename;
        if (options.FilePattern != null && !options.FilePattern.IsMatch(filename)) return;
        if (saveContext.GetProperty(AssetProps.IsReadOnly)) return;

        var language = saveContext.GetProperty(AssetProps.Language);
        if (language != null && options.Languages != null && !options.Languages.Contains(language))
            return;

        AssetLoadResult result;
        if (saveContext.GetProperty(AssetProps.UseDummyRead))
        {
            result = new AssetLoadResult(saveContext.AssetId, new object(), saveContext.Node);
        }
        else
        {
            result = options.LoaderFunc(saveContext.AssetId, language);
            if (result?.Asset == null)
            {
                if (AssetMapping.Global.IsMapped(saveContext.AssetId) && !saveContext.GetProperty(AssetProps.Optional))
                    Error($"Could not load {saveContext.AssetId} {language}");

                return;
            }
        }

        // Hacky copying of palette property to make png export/import work
        var sourcePalette = result.Node?.PaletteId ?? AssetId.None;
        if (!sourcePalette.IsNone)
        {
            saveContext = saveContext with { Node = new AssetNode(saveContext.Node) }; // Clone the node to prevent affecting any other assets that share the node
            saveContext.SetProperty(AssetProps.Palette, sourcePalette);
        }

        if (filesWritten.Add(filename))
            Info($"Saving {filename}...");

        SaveAsset(saveContext, result.Asset, assets);
    }

    void SaveAsset(AssetLoadContext targetInfo, object asset, Dictionary<string, List<(AssetLoadContext, ReadOnlyMemory<byte>)>> assets)
    {
        var loaderRegistry = Resolve<IAssetLoaderRegistry>();
        var loader = loaderRegistry.GetLoader(targetInfo.Node.Loader);

        using var s = AlbionSerdes.CreateWriter();

        try
        {
            loader.Serdes(asset, s, targetInfo);

            assets ??= [];
            if (!assets.TryGetValue(targetInfo.Filename, out var list))
            {
                list = [];
                assets[targetInfo.Filename] = list;
            }

            list.Add((targetInfo, s.GetMemory()));
        }
        catch (Exception e)
        {
            if (CoreUtil.IsCriticalException(e))
                throw;

            Error($"Could not save asset {targetInfo.AssetId}: {e}");
        }
    }
}
