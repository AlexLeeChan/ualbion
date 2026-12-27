using System;
using UAlbion.Api;
using UAlbion.Config;

namespace UAlbion.Game.Assets;

public class ModInfo
{
    readonly Lazy<AssetConfig> _assetConfig;

    public ModInfo(
        string name,
        TypeConfig typeConfig,
        Lazy<AssetConfig> assetConfig,
        ModConfig modConfig,
        AssetMapping mapping,
        IJsonUtil json,
        IFileSystem disk) // Current directory of disk should be the mod's root dir
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(disk);

        Name = name ?? throw new ArgumentNullException(nameof(name));
        _assetConfig = assetConfig ?? throw new ArgumentNullException(nameof(assetConfig));
        TypeConfig = typeConfig ?? throw new ArgumentNullException(nameof(typeConfig));
        ModConfig = modConfig ?? throw new ArgumentNullException(nameof(modConfig));

        if (!string.IsNullOrEmpty(ModConfig.AssetConfig))
        {
            if (System.IO.Path.IsPathRooted(ModConfig.AssetConfig) || ModConfig.AssetConfig.Contains("..", StringComparison.Ordinal))
            {
                throw new FormatException(
                    $"The asset path ({ModConfig.AssetConfig}) for mod {Name} " +
                    "is invalid - asset paths must be a relative path to a location inside the mod directory");
            }
        }

        ModContext = new ModContext(name, json, disk, mapping);
    }

    public string Name { get; }
    public string ShaderPath => ModConfig.ShaderPath;
    /// <summary>That of a mod with HD pictures is only read when it is needed. As long as they are off, nothing of it is</summary>
    public AssetConfig AssetConfig => _assetConfig.Value;
    public bool IsHd => HasHdPictures(Name, ModConfig);
    public static bool HasHdPictures(string name, ModConfig config) => config?.IsHd ?? name?.StartsWith("HD_", StringComparison.OrdinalIgnoreCase) == true;
    public TypeConfig TypeConfig { get; }
    public ModConfig ModConfig { get; }
    public ModContext ModContext { get; }
    public override string ToString() => $"Mod:{Name}";
}