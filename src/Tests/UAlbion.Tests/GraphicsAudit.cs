using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Only runs when ALBION_GRAPHICS_AUDIT names the folder with the lists. It takes minutes and proves nothing by itself.</summary>
public sealed class AuditFactAttribute : FactAttribute
{
    public static string Folder { get; } = Environment.GetEnvironmentVariable("ALBION_GRAPHICS_AUDIT");
    public AuditFactAttribute() => Skip = GameDataFactAttribute.Reason ?? (string.IsNullOrEmpty(Folder) ? "Only if ALBION_GRAPHICS_AUDIT is set" : null);
}

/// <summary>
/// Writes down what this program makes of the maps and pictures, so that another program that reads the files of the original by itself can
/// compare the two.
/// </summary>
[Collection(GameDataCollection.Name)]
public class GraphicsAudit
{
    static string InFolder(string name) => Path.Combine(AuditFactAttribute.Folder, name);

    /// <summary>
    /// changes.txt: "map event x y" for every event and every field from which it can happen. After each of them all fields that look different now are
    /// written, and at the end the whole map again after it was left and entered.
    /// </summary>
    [AuditFact]
    public void Changes()
    {
        var wanted = File.ReadLines(InFolder("changes.txt")).Select(x => x.Split(' ').Select(int.Parse).ToArray()).ToLookup(x => x[0]);
        var game = new HeadlessGame(true);
        game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
        using var writer = new StreamWriter(InFolder("changes_ours.txt"));
        foreach (var steps in wanted)
        {
            try { ChangeMap(game, steps, writer); }
            catch (Exception e) // The list tells which map it was. The next one has a new game
            {
                writer.WriteLine($"ERROR {steps.Key} {e.Message.ReplaceLineEndings(" ")}");
                game = new HeadlessGame(true);
                game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
            }
        }
    }

    static void ChangeMap(HeadlessGame game, IGrouping<int, int[]> steps, StreamWriter writer)
    {
        var id = new MapId(steps.Key);
        IMapData current() => game.Exchange.Resolve<IMapManager>().Current.MapData;
        void load(MapId map)
        {
            game.Do(new LoadMapEvent(map) { IsSavedGame = true }); // Without what happens at the arrival
            game.Observer.Errors.Clear();
        }

        load(id);
        var map = (BaseMapData)current();
        var before = Look(map);
        Write(id.Id, "before", before);
        writer.WriteLine($"MAP {id.Id} {map.Width} {map.Height}");
        foreach (var step in steps)
        {
            var e = map.Events[step[1]].Event;
            var source = new EventSource(id, TriggerType.Normal, (byte)step[2], (byte)step[3]);
            game.Do(new TriggerChainEvent(new TestEventSet(id.ToMapText(), new EventNode(0, e)), 0, source));
            var after = Look(map);
            writer.Write($"{step[1]} {step[2]} {step[3]}");
            for (int i = 0; i < after.Length; i++)
                if (after[i] != before[i])
                    writer.Write($" {i}:{after[i]}");
            writer.WriteLine();
            before = after;
        }

        load(new MapId(steps.Key == 300 ? 301 : 300));
        load(id);
        Write(id.Id, "again", Look((BaseMapData)current()));
    }

    static void Write(int map, string name, uint[] fields) => File.WriteAllBytes(InFolder($"map{map}_{name}.bin"), MemoryMarshal.AsBytes<uint>(fields).ToArray());

    // What the renderer gets: two numbers of tiles, or wall (or object), floor and ceiling
    static uint[] Look(BaseMapData map) => map switch
    {
        MapData2D flat => flat.Tiles.Select(x => x.Raw).ToArray(),
        MapData3D dungeon => dungeon.Contents.Select((x, i) => x | (uint)dungeon.Floors[i] << 8 | (uint)dungeon.Ceilings[i] << 16).ToArray(),
        _ => throw new ArgumentOutOfRangeException(nameof(map))
    };

    static readonly AssetType[] PictureTypes =
    [
        AssetType.TilesetGfx, AssetType.Floor, AssetType.Wall, AssetType.WallOverlay, AssetType.Object3D, AssetType.BackgroundGfx, AssetType.NpcLargeGfx,
        AssetType.NpcSmallGfx, AssetType.PartyLargeGfx, AssetType.PartySmallGfx, AssetType.MonsterGfx, AssetType.CombatBackground, AssetType.CombatGfx, AssetType.TacticalGfx,
        AssetType.ItemGfx, AssetType.CoreGfx, AssetType.Slab, AssetType.Portrait, AssetType.PartyInventoryGfx, AssetType.Picture, AssetType.AutomapGfx, AssetType.FontGfx
    ];

    /// <summary>
    /// mods.txt: the names of the mods with other pictures. Every frame of every picture as the game gets it, without them and with them. Those with them are
    /// made as small as the original by taking the average. Also which properties of the assets the mods don't have.
    /// </summary>
    [AuditFact]
    public void Pictures()
    {
        var mods = File.ReadAllText(InFolder("mods.txt")).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        HeadlessGame.Mods = ["Albion"];
        var plain = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var originals = new Dictionary<string, (ITexture Picture, Dictionary<string, string> Properties)>();
        foreach (var id in PictureTypes.SelectMany(AssetMapping.Global.EnumerateAssetsOfType))
            if (Load(plain, id) is { } picture)
                originals[id.ToString()] = (picture, Properties(plain.GetAssetInfo(id)));

        try
        {
            HeadlessGame.Mods = ["Albion", .. mods];
            var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
            using var properties = new StreamWriter(InFolder("properties.txt"));
            using var file = new BinaryWriter(File.Create(InFolder("pictures.bin")));
            using var others = new BinaryWriter(File.Create(InFolder("palettes.bin")));
            var palettes = PalettesOfPictures(assets);
            foreach (var id in PictureTypes.SelectMany(AssetMapping.Global.EnumerateAssetsOfType))
            {
                if (!originals.TryGetValue(id.ToString(), out var original))
                {
                    if (Load(assets, id) != null)
                        properties.WriteLine($"{id}\tonly in a mod");
                    continue;
                }

                var info = Properties(assets.GetAssetInfo(id));
                bool isNamed = info.GetValueOrDefault("Filename") != original.Properties.GetValueOrDefault("Filename");
                if (Load(assets, id) is not { } picture || !isNamed || original.Picture.Width == picture.Width && original.Picture.Height == picture.Height)
                {
                    properties.WriteLine($"{id}\t{(isNamed ? "named by a mod, but the original is shown" : "no other picture")}");
                    continue;
                }

                foreach (var (name, value) in original.Properties)
                    if (!info.TryGetValue(name, out var other))
                        properties.WriteLine($"{id}\tmissing\t{name}\t{value}");
                    else if (other != value)
                        properties.WriteLine($"{id}\tdifferent\t{name}\t{value}\t{other}");

                Write(file, assets, id, original.Picture, picture);

                // The first 192 colours are others on every map. A picture with fixed colours can't follow them
                if (picture is IReadOnlyTexture<uint> and not PaletteShadedTexture && original.Picture is IReadOnlyTexture<byte> bytes)
                {
                    int count = bytes.PixelData.ToArray().Count(x => x is > 0 and < 192);
                    if (count > 0)
                        properties.WriteLine($"{id}\tfixed colours\t{count} pixels");
                }

                foreach (var (paletteId, time) in palettes[id].Distinct())
                    Write(others, assets, id, original.Picture, picture, paletteId, time, 1);
            }
        }
        finally { HeadlessGame.Mods = ["Albion"]; }
    }

    // With which colours is it shown? On every map by day and by night, and those that move at another moment. Monsters fight before every background
    static ILookup<AssetId, (PaletteId, int)> PalettesOfPictures(IAssetManager assets)
    {
        var result = new List<(AssetId Picture, PaletteId Palette)>();
        foreach (var map in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => assets.LoadMap(x)).OfType<MapData3D>())
        {
            var labyrinth = assets.LoadLabyrinthData(map.LabDataId);
            var pictures = labyrinth.Walls.Select(x => (AssetId)x.SpriteId).Concat(labyrinth.Walls.SelectMany(x => x.Overlays).Select(x => (AssetId)x.SpriteId))
                .Concat(labyrinth.FloorAndCeilings.Select(x => (AssetId)x.SpriteId)).Concat(labyrinth.Objects.Select(x => (AssetId)x.Id)).Append(labyrinth.BackgroundId);
            result.AddRange(pictures.Select(x => (x, map.PaletteId)));
        }

        foreach (var background in AssetMapping.Global.EnumerateAssetsOfType(AssetType.CombatBackground))
        {
            var palette = (PaletteId)assets.GetAssetProperty(background, UAlbion.Config.Properties.AssetProps.Palette);
            if (!palette.IsNone)
                result.AddRange(AssetMapping.Global.EnumerateAssetsOfType(AssetType.MonsterGfx).Append(background).Select(x => (x, palette)));
        }

        return result.Where(x => !x.Picture.IsNone).Distinct().SelectMany(x =>
        {
            var night = NightPalettes.Load(x.Palette, assets.LoadPalette(x.Palette), assets);
            (AssetId Picture, PaletteId Palette, int Time)[] all = [(x.Picture, x.Palette, 0), (x.Picture, x.Palette, 3)];
            return night == null ? all : [.. all, (x.Picture, PaletteId.FromUInt32(night.Id), 0)];
        }).ToLookup(x => x.Picture, x => (x.Palette, x.Time));
    }

    static ITexture Load(IAssetManager assets, AssetId id) => id.Type == AssetType.TilesetGfx ? assets.LoadTileGraphics(id)?.Texture : assets.LoadTexture(id);

    static Dictionary<string, string> Properties(AssetNode node)
    {
        var result = new Dictionary<string, string>();
        var parent = typeof(AssetNode).GetField("_parent", BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException("AssetNode._parent");
        for (; node != null; node = (AssetNode)parent.GetValue(node))
            foreach (var (name, value) in node.Properties ?? [])
                result.TryAdd(name, value?.ToString());
        return result;
    }

    // Name, palette, kind, then for every frame the sizes, the original and the other one
    static void Write(BinaryWriter file, IAssetManager assets, AssetId id, ITexture original, ITexture picture)
    {
        var paletteId = GetPalette(assets, id, picture);
        Write(file, assets, id, original, picture, paletteId.IsNone ? Base.Palette.Common : paletteId, 0, int.MaxValue);
    }

    static void Write(BinaryWriter file, IAssetManager assets, AssetId id, ITexture original, ITexture picture, PaletteId paletteId, int time, int maxFrames)
    {
        var palette = assets.LoadPalette(paletteId).GetPaletteAtTime(time);
        file.Write(id.ToString());
        file.Write($"{(AssetId)paletteId}{(time == 0 ? "" : $" at {time}")}");
        file.Write(picture.GetType().Name);
        file.Write(TextureScale.Get(picture));
        file.Write(Math.Min(original.Regions.Count, maxFrames));
        file.Write(Math.Min(picture.Regions.Count, maxFrames));
        for (int i = 0; i < Math.Min(Math.Max(original.Regions.Count, picture.Regions.Count), maxFrames); i++)
        {
            var a = i < original.Regions.Count ? original.Regions[i] : null;
            var b = i < picture.Regions.Count ? picture.Regions[i] : null;
            file.Write((ushort)(a?.Width ?? 0));
            file.Write((ushort)(a?.Height ?? 0));
            file.Write((ushort)(b?.Width ?? 0));
            file.Write((ushort)(b?.Height ?? 0));
            if (a == null || b == null || a.Width * a.Height == 0 || b.Width * b.Height == 0)
                continue;

            file.Write(Shrink(original, i, palette, a.Width, a.Height));
            file.Write(Shrink(picture, i, palette, a.Width, a.Height));
        }
    }

    // True-colour pictures were painted with the palette in the name of their file
    static PaletteId GetPalette(IAssetManager assets, AssetId id, ITexture picture)
    {
        if (picture is IReadOnlyTexture<uint>)
        {
            var loaded = assets.Exchange().Resolve<IModApplier>().LoadAssetAndNode(id)?.Node;
            if (loaded != null && !loaded.PaletteId.IsNone)
                return loaded.PaletteId;
        }

        return assets.GetAssetProperty(id, UAlbion.Config.Properties.AssetProps.Palette);
    }

    static byte[] Shrink(ITexture picture, int frame, ReadOnlySpan<uint> palette, int width, int height)
    {
        var region = picture.Regions[frame];
        var sums = new long[width * height * 5];
        for (int y = 0; y < region.Height; y++)
        {
            for (int x = 0; x < region.Width; x++)
            {
                int from = region.PixelOffset + y * picture.Width + x;
                int to = 5 * (y * height / region.Height * width + x * width / region.Width);
                uint colour = picture switch
                {
                    PaletteShadedTexture shaded => PaletteShadedTexture.PaletteIndex(shaded.PixelData[from]) == 0 ? 0 : PaletteShadedTexture.Shade(shaded.PixelData[from], palette),
                    IReadOnlyTexture<byte> bytes => bytes.PixelData[from] == 0 ? 0 : palette[bytes.PixelData[from]] | 0xff000000,
                    IReadOnlyTexture<uint> colours => colours.PixelData[from],
                    _ => throw new ArgumentOutOfRangeException(nameof(picture), picture.GetType().Name)
                };

                uint alpha = colour >> 24;
                for (int c = 0; c < 3; c++)
                    sums[to + c] += (colour >> 8 * c & 0xff) * alpha;
                sums[to + 3] += alpha;
                sums[to + 4]++;
            }
        }

        var result = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            for (int c = 0; c < 3; c++)
                result[4 * i + c] = (byte)(sums[5 * i + 3] == 0 ? 0 : sums[5 * i + c] / sums[5 * i + 3]);
            result[4 * i + 3] = (byte)(sums[5 * i + 4] == 0 ? 0 : sums[5 * i + 3] / sums[5 * i + 4]);
        }

        return result;
    }
}

static class AuditExtensions
{
    public static EventExchange Exchange(this IAssetManager assets) =>
        (EventExchange)typeof(Component)
            .GetProperty("Exchange", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(assets);
}
