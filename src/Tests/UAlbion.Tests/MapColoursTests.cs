using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Game;
using UAlbion.Game.Assets;
using Xunit;

namespace UAlbion.Tests;

/// <summary>HD pictures on 3D maps with another palette than they were painted with</summary>
[Collection(GameDataCollection.Name)]
public class MapColoursTests
{
    const int Limit = 40; // So far does a speckle stand out from what is around it
    const double MostSpeckles = 1; // In %. More than this can be seen
    const int Step = 3; // Every third texel in both directions, the others say the same

    /// <summary>Two variables of the environment may say where a list of all of them and the pictures of the worst ones should go</summary>
    static readonly string Folder = Environment.GetEnvironmentVariable("ALBION_MAP_COLOURS");

    static readonly int[] WantedMaps = (Environment.GetEnvironmentVariable("ALBION_MAP_COLOURS_MAPS") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();

    sealed class HdFactAttribute : FactAttribute { public HdFactAttribute() { if (HdGraphicsTests.HdMods.Length == 0) Skip = "Needs the mods with HD pictures"; } }

    sealed record Shown(AssetId Id, PaletteId Palette, List<MapId> Maps, PaletteShadedTexture Picture, IReadOnlyTexture<byte> Original, IPalette Colours, bool IsSpoiled)
    {
        public double Hd, Former, InOriginal;
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Id};{Palette};{string.Join(" ", Maps.Select(x => x.Id))};{IsSpoiled};{Hd:F2};{Former:F2};{InOriginal:F2}");
    }

    static HeadlessGame Open()
    {
        var before = HeadlessGame.Mods;
        HeadlessGame.Mods = ["Albion", .. HdGraphicsTests.HdMods];
        try { return new HeadlessGame(); }
        finally { HeadlessGame.Mods = before; }
    }

    /// <summary>What really is somewhere on a map: in its fields, as one of its people, or brought there by an event</summary>
    static ILookup<(AssetId Picture, PaletteId Palette), MapId> FindPlaces(IAssetManager assets)
    {
        var maps = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => assets.LoadMap(x)).OfType<MapData3D>().ToDictionary(x => x.Id);
        var fields = maps.Keys.ToDictionary(x => x, _ => new HashSet<int>());
        var grounds = maps.Keys.ToDictionary(x => x, _ => new HashSet<int>());
        foreach (var map in maps.Values)
        {
            fields[map.Id].UnionWith(map.Contents.Select(x => (int)x));
            grounds[map.Id].UnionWith(map.Floors.Concat(map.Ceilings).Select(x => (int)x));
            fields[map.Id].UnionWith(map.Npcs.Where(x => x is { SpriteOrGroup.Type: AssetType.ObjectGroup }).Select(x => x.SpriteOrGroup.Id));
            foreach (var e in map.Events.Select(x => x.Event))
            {
                if (e is Formats.MapEvents.ChangeIconEvent change && fields.ContainsKey(change.MapId.IsNone ? map.Id : change.MapId))
                {
                    var goal = change.MapId.IsNone ? map.Id : change.MapId;
                    if (change.ChangeType == Formats.MapEvents.IconChangeType.Wall) fields[goal].Add(change.Value);
                    if (change.ChangeType is Formats.MapEvents.IconChangeType.Floor or Formats.MapEvents.IconChangeType.Ceiling) grounds[goal].Add(change.Value);
                }
                else if (e is Formats.MapEvents.ChangeNpcSpriteEvent { SpriteOrGroup.Type: AssetType.ObjectGroup } other) fields[map.Id].Add(other.SpriteOrGroup.Id);
            }
        }

        var result = new List<((AssetId, PaletteId), MapId)>();
        foreach (var map in maps.Values)
        {
            if (assets.LoadLabyrinthData(map.LabDataId) is not { } labyrinth)
                continue;

            var ids = new HashSet<AssetId> { (AssetId)labyrinth.BackgroundId };
            foreach (int field in fields[map.Id])
            {
                if (field is >= 1 and <= 100 && field <= labyrinth.ObjectGroups.Count)
                    ids.UnionWith(labyrinth.ObjectGroups[field - 1].SubObjects.Where(x => x != null && x.ObjectInfoNumber < labyrinth.Objects.Count).Select(x => labyrinth.Objects[x.ObjectInfoNumber]).Where(x => x != null).Select(x => (AssetId)x.Id));
                else if (field > 100 && field - 101 < labyrinth.Walls.Count && labyrinth.Walls[field - 101] is { } wall)
                    ids.UnionWith(wall.Overlays.Select(x => (AssetId)x.SpriteId).Prepend((AssetId)wall.SpriteId));
            }

            foreach (int ground in grounds[map.Id])
                if (ground >= 1 && ground <= labyrinth.FloorAndCeilings.Count && labyrinth.FloorAndCeilings[ground - 1] is { } floor)
                    ids.Add((AssetId)floor.SpriteId);
            result.AddRange(ids.Where(x => !x.IsNone).Select(x => ((x, map.PaletteId), map.Id)));
        }

        return result.ToLookup(x => x.Item1, x => x.Item2);
    }

    /// <summary>
    /// % of the texels that stand out from what is around them, and at least twice as much as with the colours the picture was painted with. Without the
    /// second the highlights of every picture would count that is merely a little brighter on its map
    /// </summary>
    static double CountSpeckles(int width, int height, Func<int, int, uint> shown, Func<int, int, uint> painted, Func<int, int, bool> isSolid, int reach, int step)
    {
        long count = 0, all = 0;
        int size = (2 * reach + 1) * (2 * reach + 1);
        var a = new uint[size];
        var b = new uint[size];
        var channel = new byte[size];
        int standsOut(uint[] pixels)
        {
            int most = 0;
            for (int shift = 0; shift < 24; shift += 8)
            {
                for (int i = 0; i < size; i++) channel[i] = (byte)(pixels[i] >> shift);
                byte own = channel[size / 2];
                Array.Sort(channel);
                most = Math.Max(most, Math.Abs(own - channel[size / 2]));
            }

            return most;
        }

        for (int y = reach; y < height - reach; y += step)
        {
            for (int x = reach; x < width - reach; x += step)
            {
                bool isInside = true;
                for (int i = 0; i < size && isInside; i++)
                {
                    int px = x + i % (2 * reach + 1) - reach, py = y + i / (2 * reach + 1) - reach;
                    isInside = isSolid(px, py);
                    if (isInside) (a[i], b[i]) = (shown(px, py), painted(px, py));
                }

                if (!isInside) continue;
                all++;
                if (standsOut(a) is var here && here > Limit && here >= 2 * standsOut(b)) count++;
            }
        }

        return all == 0 ? 0 : 100.0 * count / all;
    }

    /// <summary>The worst moment of a colour cycle counts</summary>
    static double CountSpeckles(PaletteShadedTexture picture, PaletteShadedTexture asPainted, IPalette palette, uint[] painted)
    {
        double worst = 0;
        int rows = palette.Texture.Height;
        bool isMoving = palette.AnimatedEntries.Any(x => picture.UsedIndices.Contains(x.Item1));
        foreach (int row in isMoving ? new[] { 0, rows / 3, 2 * rows / 3 }.Distinct() : [0])
        {
            var colours = palette.Texture.PixelData.Slice(row * 256, 256).ToArray();
            for (int frame = 0; frame < picture.Regions.Count; frame++)
            {
                var region = picture.Regions[frame];
                int start = region.PixelOffset;
                worst = Math.Max(worst, CountSpeckles(region.Width, region.Height,
                    (x, y) => PaletteShadedTexture.Shade(picture.PixelData[start + y * picture.Width + x], colours),
                    (x, y) => PaletteShadedTexture.Shade(asPainted.PixelData[start + y * picture.Width + x], painted),
                    (x, y) => PaletteShadedTexture.PaletteIndex(picture.PixelData[start + y * picture.Width + x]) != 0, 2, Step));
            }
        }

        return worst;
    }

    static double CountSpeckles(IReadOnlyTexture<byte> original, IPalette palette, uint[] painted)
    {
        double worst = 0;
        var colours = palette.Texture.PixelData[..256].ToArray();
        for (int frame = 0; frame < original.Regions.Count; frame++)
        {
            var region = original.Regions[frame];
            byte at(int x, int y) => original.PixelData[region.PixelOffset + y * original.Width + x];
            worst = Math.Max(worst, CountSpeckles(region.Width, region.Height, (x, y) => colours[at(x, y)], (x, y) => painted[at(x, y)], (x, y) => at(x, y) != 0, 1, 1));
        }

        return worst;
    }

    static List<Shown> FindShown(HeadlessGame game, bool isMeasured)
    {
        var assets = game.Exchange.Resolve<IAssetManager>();
        var mods = game.Exchange.Resolve<IModApplier>();
        var places = FindPlaces(assets);
        var ids = places.Select(x => x.Key.Picture).Distinct().ToList();
        var hd = mods.ReadPictures(true, ids, false, default).Result;
        var originals = mods.ReadPictures(false, ids, false, default).Result;
        var result = new List<Shown>();
        foreach (var place in places)
        {
            if (!hd.TryGetValue(place.Key.Picture, out var loaded) || loaded.Asset is not PaletteShadedTexture picture || originals[place.Key.Picture].Asset is not IReadOnlyTexture<byte> original)
                continue;

            var palette = assets.LoadPalette(place.Key.Palette);
            foreach (var maps in place.GroupBy(x => PictureColours.IsSpoiled(place.Key.Picture, x, place.Key.Palette)))
                result.Add(new Shown(place.Key.Picture, place.Key.Palette, [.. maps.OrderBy(x => x.Id)], picture, original, palette, maps.Key));
        }

        if (isMeasured)
            Parallel.ForEach(result.Where(x => !ReferenceEquals(x.Picture.For(x.Colours), x.Picture)), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) }, x =>
            {
                var painted = x.Picture.Painted.ToArray();
                x.Hd = CountSpeckles(x.Picture.For(x.Colours, x.IsSpoiled), x.Picture, x.Colours, painted);
                x.InOriginal = CountSpeckles(x.Original, x.Colours, painted);
                if (Folder != null) x.Former = CountSpeckles(x.Picture, x.Picture, x.Colours, painted);
            });
        return result;
    }

    static void Save(string name, int width, int height, Func<int, int, uint> pixel)
    {
        var pixels = new uint[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = pixel(x, y);
        using var image = SixLabors.ImageSharp.Image.LoadPixelData<SixLabors.ImageSharp.PixelFormats.Rgba32>(System.Runtime.InteropServices.MemoryMarshal.AsBytes<uint>(pixels), width, height);
        using var file = File.Create(Path.Combine(Folder, name));
        image.Save(file, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
    }

    /// <summary>The worst frame is as good as any: the first. Original and HD as painted, original, former rule and rule of today on the map</summary>
    static void Save(Shown x)
    {
        var colours = x.Colours.Texture.PixelData[..256].ToArray();
        var painted = x.Picture.Painted.ToArray();
        var name = $"{x.Id.Type}_{x.Id.Id}_{x.Palette.Id}_{x.Maps[0].Id}";
        var (region, old) = (x.Picture.Regions[0], x.Original.Regions[0]);
        void hd(string kind, PaletteShadedTexture picture, uint[] with) => Save($"{name}_{kind}.png", region.Width, region.Height, (px, py) =>
            picture.PixelData[region.PixelOffset + py * picture.Width + px] is var texel && PaletteShadedTexture.PaletteIndex(texel) == 0 ? 0 : PaletteShadedTexture.Shade(texel, with));
        void original(string kind, uint[] with) => Save($"{name}_{kind}.png", old.Width, old.Height, (px, py) =>
            x.Original.PixelData[old.PixelOffset + py * x.Original.Width + px] is var index && index == 0 ? 0 : with[index] | 0xff000000);
        original("1", painted);
        hd("2", x.Picture, painted);
        original("3", colours);
        hd("4", x.Picture, colours);
        hd("5", x.Picture.For(x.Colours), colours);
        hd("6", x.Picture.For(x.Colours, true), colours);
    }

    /// <summary>Every HD picture of every 3D map, as it is shown there. A new one that is full of speckles is found here</summary>
    [HdFact]
    public void NoPictureIsSpeckledOnItsMap()
    {
        var all = FindShown(Open(), true);
        Assert.True(all.Count > 500, $"Only {all.Count} pictures");
        if (Folder != null)
        {
            File.WriteAllLines(Path.Combine(Folder, "map_colours.csv"), all.Where(x => !ReferenceEquals(x.Picture.For(x.Colours), x.Picture)).OrderByDescending(x => x.Hd).Select(x => x.ToString()).Prepend("picture;palette;maps;spoiled;hd;former;original"));
            File.WriteAllLines(Path.Combine(Folder, "names.txt"), all.Select(x => $"{x.Id};{x.Palette};{x.Id.Type}_{x.Id.Id}_{x.Palette.Id}").Distinct());
            foreach (var x in all.Where(x => x.Former > MostSpeckles || x.InOriginal > MostSpeckles || x.Hd > MostSpeckles || x.Maps.Any(y => WantedMaps.Contains(y.Id)))) Save(x);
        }

        // Where the original is like that as well it is meant, or it is on the list
        var bad = all.Where(x => x.Hd > MostSpeckles && x.Hd > x.InOriginal).OrderByDescending(x => x.Hd).ToList();
        Assert.True(bad.Count == 0, $"{bad.Count} of {all.Count}:\n{string.Join('\n', bad.Take(40))}");
    }

    /// <summary>The measure itself: a picture with the former rule must not get through</summary>
    [HdFact]
    public void ABrokenPictureIsFound()
    {
        var kossotto = FindShown(Open(), false).Single(x => x.Id == (AssetId)(MapObjectId)Base.DungeonObject.BeardyCelt2 && x.Palette.Id == 13);
        Assert.Equal([(MapId)Base.Map.DeviceMaker3D3], kossotto.Maps);
        var painted = kossotto.Picture.Painted.ToArray();
        Assert.True(CountSpeckles(kossotto.Picture, kossotto.Picture, kossotto.Colours, painted) > 2 * MostSpeckles, "With the former rule");
        Assert.True(CountSpeckles(kossotto.Picture.For(kossotto.Colours), kossotto.Picture, kossotto.Colours, painted) < MostSpeckles, "With the softer one");
        Assert.True(CountSpeckles(kossotto.Picture.For(kossotto.Colours, true), kossotto.Picture, kossotto.Colours, painted) < 0.1, "With his own colours");
    }

    /// <summary>Each of them is on that map, and has HD pictures that would look different. Otherwise the list says something else than it does</summary>
    [HdFact]
    public void EveryExceptionIsNeeded()
    {
        var all = FindShown(Open(), false).Where(x => x.IsSpoiled).ToList();
        Assert.Equal(PictureColours.AllSpoiled.Count, all.Count);
        Assert.All(all, x => Assert.NotSame(x.Picture, x.Picture.For(x.Colours, true)));
    }

    /// <summary>On a map with the palette it was painted with it is the very same picture, at each hour and for each step of a cycle</summary>
    [HdFact]
    public void WithItsOwnPaletteNothingChanges()
    {
        int count = 0;
        foreach (var x in FindShown(Open(), false))
        {
            var colours = x.Colours.Texture.PixelData[..256].ToArray();
            var painted = x.Picture.Painted.ToArray();
            if (!colours.SequenceEqual(painted))
                continue;
            count++;
            Assert.Same(x.Picture, new PictureColours(x.Colours, x.Maps[0]).Of(x.Picture));
        }

        Assert.True(count > 400, $"Only {count}");
    }

    /// <summary>Pictures of the original, and everything if the player wants the former rule</summary>
    [GameDataFact]
    public void TheOriginalIsLeftAlone()
    {
        var game = new HeadlessGame();
        var assets = game.Exchange.Resolve<IAssetManager>();
        var picture = assets.LoadTexture((MapObjectId)Base.DungeonObject.BeardyCelt2);
        Assert.IsAssignableFrom<IReadOnlyTexture<byte>>(picture);
        Assert.Same(picture, new PictureColours(assets.LoadPalette((PaletteId)(Base.Palette)13), (MapId)Base.Map.DeviceMaker3D3).Of(picture));
        Assert.Same(picture, PictureColours.AsTheyAre.Of(picture));
    }

    /// <summary>Who stands beside a map finds its pictures with its colours already, so going there takes no longer than before</summary>
    [HdFact]
    public void TheNextMapsGetTheirColoursAhead()
    {
        var game = Open();
        var assets = game.Exchange.Resolve<IAssetManager>();
        var mods = game.Exchange.Resolve<IModApplier>();
        var goal = (MapId)Base.Map.DeviceMaker3D3;
        var from = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => assets.LoadMap(x)).OfType<BaseMapData>()
            .First(x => x.Id != goal && x.Events.Select(y => y.Event).OfType<Formats.MapEvents.TeleportEvent>().Any(y => y.MapId == goal)).Id;
        AssetId kossotto = (MapObjectId)Base.DungeonObject.BeardyCelt2;
        mods.AddPicture(mods.ReadPictures(true, [kossotto], false, default).Result[kossotto], true);
        var picture = (PaletteShadedTexture)mods.GetPicture(kossotto, true).Asset;
        var colours = new PictureColours(assets.LoadPalette((PaletteId)(Base.Palette)13), goal);
        var ahead = new PicturesAhead(mods, game.Exchange.Resolve<Api.IFileSystem>(), game.Exchange.Resolve<IPathResolver>());

        ahead.Colour(from, () => false, default).Wait();
        Assert.Null(colours.Find(picture)); // No room
        ahead.Colour(from, () => true, default).Wait();
        Assert.NotNull(colours.Find(picture));
        Assert.Same(colours.Find(picture), colours.Of(picture));
        Assert.Same(picture.For(colours.Palette, true), colours.Of(picture)); // His own colours there
    }
}
