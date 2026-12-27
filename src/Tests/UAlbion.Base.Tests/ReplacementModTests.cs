using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Config.Properties;
using UAlbion.Formats;
using UAlbion.Formats.Ids;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Base.Tests;

/// <summary>A mod with larger true-colour pictures, loaded on top of the data of the game.</summary>
public class ReplacementModTests(ITestOutputHelper output)
{
    const string ModName = "ReplacementTest";
    const int Scale = 4;

    IAssetManager Load()
    {
        AssetMapping.GlobalIsThreadLocal = true;
        var disk = new MockFileSystem(true);
        var root = ConfigUtil.FindBasePath(disk);
        if (!File.Exists(Path.Combine(root, "ALBION", "CD", "XLDLIBS", "COMBACK0.XLD")))
        {
            output.WriteLine("The data of the game is not there, test skipped");
            return null;
        }

        var dir = Path.Combine(root, "mods", ModName);
        disk.CreateDirectory(Path.Combine(dir, "Bg"));
        disk.CreateDirectory(Path.Combine(dir, "Sky"));
        disk.WriteAllText(Path.Combine(dir, "modinfo.json"),
            $$"""{ "Name": "{{ModName}}", "Version": "1.0.0", "Dependencies": ["Albion"], "InheritTypeConfigFrom": "Base", "AssetConfig": "assets.json" }""");
        disk.WriteAllText(Path.Combine(dir, "assets.json"),
            """
            {
              "combg.1-*": { "Files": { "Bg": {} }, "Loader": "png32", "Container": "dir", "Pattern": "{id}_p{pal}_{name}.png", "LogicalScale": 4 },
              "itemgfx.1-*": { "Files": { "Things.png": {} }, "Loader": "pngsheet", "Container": "raw", "Width": 64, "Height": 64, "LogicalScale": 4 },
              "3dbg.1-*": { "Files": { "Sky": {} }, "Loader": "png32", "Container": "dir", "Pattern": "{id}_p{pal}_{name}.png", "LogicalScale": 4, "FollowPalette": true }
            }
            """);

        var original = AssetSystem.SetupSimple(disk, AssetMapping.Global, "Albion").Resolve<IAssetManager>();
        Write(CombatBackground.Dungeon, Palette.DungeonCombat, "Bg");
        WriteThings();
        Write(DungeonBackground.EarlyGameS, (Palette)3, "Sky");
        return AssetSystem.SetupSimple(disk, AssetMapping.Global, ModName).Resolve<IAssetManager>();

        void WriteThings() // 32 in a row, as large as the sheet of the HD mod
        {
            var palette = original.LoadPalette(Palette.Common).GetUnambiguousPalette();
            using var image = new Image<Rgba32>(2048, 1024);
            for (int i = 0; i < 32 * 14; i++)
                for (int j = 0; j < 64 * 64; j++)
                    image[i % 32 * 64 + j % 64, i / 32 * 64 + j / 64] = new Rgba32(palette[200 + i % 40]);
            disk.CreateDirectory(Path.Combine(dir, "Things.png")); // That is how the HD mod has it
            disk.WriteAllBytes(Path.Combine(dir, "Things.png", "Things.png"), FormatUtil.BytesFromStream(x => image.SaveAsPng(x)));
        }

        void Write(SpriteId id, Palette paletteId, string folder)
        {
            var source = (IReadOnlyTexture<byte>)original.LoadTexture(id);
            var palette = original.LoadPalette(paletteId).GetPaletteAtTime(0).ToArray();
            var region = source.GetRegionBuffer(0);
            var pixels = new Rgba32[region.Width * Scale * region.Height * Scale];
            for (int i = 0; i < pixels.Length; i++)
            {
                int x = i % (region.Width * Scale) / Scale, y = i / (region.Width * Scale) / Scale;
                pixels[i] = new Rgba32(palette[region.Buffer[y * region.Stride + x]] | 0xff000000);
            }

            using var image = Image.LoadPixelData<Rgba32>(pixels, region.Width * Scale, region.Height * Scale);
            disk.WriteAllBytes(Path.Combine(dir, folder, $"{id.Id}_p{(int)paletteId}_X.png"), FormatUtil.BytesFromStream(x => image.SaveAsPng(x)));
        }
    }

    [Fact]
    public void CombatPaletteIsKnownWhenTheBackgroundIsReplaced()
    {
        if (Load() is not { } assets) return;

        SpriteId background = CombatBackground.Dungeon;
        Assert.Equal(new System.Numerics.Vector2(360, 192), assets.LoadTexture(background).LogicalSize());
        Assert.Equal(360 * Scale, assets.LoadTexture(background).Width);

        // The mod does not name a palette, so its own entry has none ...
        Assert.True(assets.GetAssetInfo(background).PaletteId.IsNone);
        // ... but the fight needs the one the game has for it.
        Assert.Equal((AssetId)(PaletteId)Palette.DungeonCombat, assets.GetAssetProperty(background, AssetProps.Palette));

        // The palette in the file name of one background says nothing about the next fight.
        Assert.Equal((AssetId)(PaletteId)Palette.DesertCombat, assets.GetAssetProperty((SpriteId)CombatBackground.Desert, AssetProps.Palette));
    }

    /// <summary>
    /// The pictures of all things are one sheet of 2048 x 1024 in a folder of the same name. It was not found, and if it had been, it could not have been read:
    /// the program showed the original pictures without a word
    /// </summary>
    [Fact]
    public void ALargeSheetOfThings()
    {
        if (Load() is not { } assets) return;

        var things = Assert.IsAssignableFrom<IReadOnlyTexture<byte>>(assets.LoadTexture((SpriteId)ItemGfx.ItemSprites));
        Assert.Equal(new System.Numerics.Vector2(16, 16), things.LogicalSize(33));
        Assert.Equal(448, things.Regions.Count);
        Assert.Equal(201, things.GetRegionBuffer(41).Buffer[0]);
    }

    [Fact]
    public void FollowPaletteCombinesTheReplacementWithTheOriginal()
    {
        if (Load() is not { } assets) return;

        var sky = Assert.IsType<PaletteShadedTexture>(assets.LoadTexture((SpriteId)DungeonBackground.EarlyGameS));
        Assert.Equal(Scale, TextureScale.Get(sky));
        Assert.True(sky.UsedIndices.Count > 10);
        Assert.IsAssignableFrom<IReadOnlyTexture<uint>>(assets.LoadTexture((SpriteId)CombatBackground.Dungeon));
        Assert.IsNotType<PaletteShadedTexture>(assets.LoadTexture((SpriteId)CombatBackground.Dungeon));
    }
}
