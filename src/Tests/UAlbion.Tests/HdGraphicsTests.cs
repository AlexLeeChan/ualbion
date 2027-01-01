using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Textures;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Scenes;
using UAlbion.Game.Tests;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// HD graphics on and off while playing (F11, the options, the extras). Afterwards everything is as if the program had been started that way:
/// all pictures that are drawn, on every screen. And nothing else than the pictures is different
/// </summary>
[Collection(GameDataCollection.Name)]
public sealed class HdGraphicsTests : IDisposable
{
    static string ModFolder => Path.Combine(GameDataFactAttribute.BasePath, "mods");
    internal static readonly string[] HdMods = GameDataFactAttribute.BasePath == null || !Directory.Exists(ModFolder)
        ? []
        : Directory.GetDirectories(ModFolder, "HD_*").Where(x => File.Exists(Path.Combine(x, "modinfo.json"))).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();

    sealed class HdFactAttribute : FactAttribute { public HdFactAttribute() { if (HdMods.Length == 0) Skip = "Needs the mods with HD pictures"; } }
    sealed class HdTheoryAttribute : TheoryAttribute { public HdTheoryAttribute() { if (HdMods.Length == 0) Skip = "Needs the mods with HD pictures"; } }

    readonly Func<long> _rubbish = PictureStore.Rubbish;
    readonly Func<bool> _isPcFull = PictureStore.IsPcFull;

    /// <summary>What else runs on this PC, or has run in this program before, is not the business of these tests</summary>
    public HdGraphicsTests() => (PictureStore.MemoryOfProgram, PictureStore.Rubbish, PictureStore.IsPcFull) = (() => 500L << 20, () => 0, () => false);

    public void Dispose()
    {
        PictureStore.MemoryOfProgram = () => Environment.WorkingSet;
        PictureStore.Rubbish = _rubbish;
        PictureStore.IsPcFull = _isPcFull;
        UAlbion.Game.Assets.AssetCache.Now = () => DateTime.UtcNow;
        HeadlessGame.Mods = ["Albion"];
        HeadlessGame.IsHidden = null;
        HeadlessGame.Settings = null;
        HeadlessGame.Full = false;
        HeadlessGame.IsReadingAhead = false;
        HeadlessGame.Random = null;
        if (GameDataFactAttribute.BasePath != null && Directory.Exists(MadeUpFolder))
            Directory.Delete(MadeUpFolder, true);
    }

    const string MadeUp = "_CorrectionTest"; // Nothing with such a name gets into the repository
    static string MadeUpFolder => Path.Combine(ModFolder, MadeUp);

    /// <summary>A mod that also has frames of windows and their backgrounds, and tiles with another lowest corner</summary>
    static void BuildMod(string map, int missingTiles = 0)
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var (mapId, _) = (MapId.Parse(map.Split(' ')[0]), 0);
        var data = (UAlbion.Formats.Assets.Maps.MapData2D)assets.LoadMap(mapId);
        var tiles = assets.LoadTileGraphics(data.TilesetId.ToTilesetGfx()).Texture;
        int set = data.TilesetId.Id, palette = data.PaletteId.Id;
        Directory.CreateDirectory(Path.Combine(MadeUpFolder, "Core"));
        Directory.CreateDirectory(Path.Combine(MadeUpFolder, "Tiles"));
        File.WriteAllText(Path.Combine(MadeUpFolder, "modinfo.json"), """{ "Name": "Made up", "Description": "", "Author": "", "Version": "0.1.0", "IsHd": true, "Dependencies": [ "Albion" ], "InheritTypeConfigFrom": "Base", "AssetConfig": "assets.json" }""");
        File.WriteAllText(Path.Combine(MadeUpFolder, "assets.json"), $$"""
            { "coregfx.0-*": { "Files": { "Core": {} }, "Loader": "png8", "Container": "dir", "Pattern": "{id}_{frame}_{name}.png", "Palette": "pal.0", "LogicalScale": 4 },
              "tilegfx.{{set}}": { "Files": { "Tiles": {} }, "Loader": "pngtile8", "Container": "dir", "Pattern": "{id}_{frame}.png", "Palette": "pal.{{palette}}" } }
            """);
        var colour = new Rgba32(200, 40, 40, 255);
        for (int id = (int)Base.CoreGfx.UiBackground; id <= (int)Base.CoreGfx.UiWindowBottomRight; id++)
        {
            var region = assets.LoadTexture((SpriteId)(Base.CoreGfx)id).Regions[0];
            using var image = new Image<Rgba32>(region.Width * 4, region.Height * 4, colour);
            image.SaveAsPng(Path.Combine(MadeUpFolder, "Core", $"{id}_0_{(Base.CoreGfx)id}.png"));
        }

        var tile = Path.Combine(MadeUpFolder, "Tiles", $"{set}_0.png");
        using (var image = new Image<Rgba32>(64, 64, colour))
            image.SaveAsPng(tile);
        for (int i = 1; i < tiles.Regions.Count - missingTiles; i++)
            File.Copy(tile, Path.Combine(MadeUpFolder, "Tiles", $"{set}_{i}.png"));
    }

    sealed class SameChance : ServiceComponent<IRandom>, IRandom { readonly Random _random = new(5); public int Generate(int max) => max <= 0 ? 0 : _random.Next(max); }

    /// <summary>What the walls and floors in 3D are put together from</summary>
    sealed class Etm : ServiceComponent<IEtmManager>, IEtmManager
    {
        public List<Tilemap> Maps { get; } = [];
        public int Made { get; private set; }
        public IExtrudedTilemap CreateTilemap(TilemapRequest request) { var map = new Tilemap { IsSmooth = request.SmoothTextures }; Made++; if (!request.IsHidden) Maps.Add(map); return map; }
        public void HideTilemap(IExtrudedTilemap tilemap) => Maps.Remove((Tilemap)tilemap);
        public void ShowTilemap(IExtrudedTilemap tilemap) => Maps.Add((Tilemap)tilemap);
    }

    sealed class Tilemap : IExtrudedTilemap
    {
        public List<(string What, ITexture Texture)> Pictures { get; } = [];
        public Dictionary<int, string> Tiles { get; } = [];
        public bool IsSmooth { get; init; }
        public DungeonTilemapPipeline RendererId { get; set; }
        public Vector3 Scale { get; set; }
        public Vector3 Rotation { get; set; }
        public Vector3 Origin { get; set; }
        public Vector3 HorizontalSpacing { get; set; }
        public Vector3 VerticalSpacing { get; set; }
        public uint Width { get; set; }
        public uint AmbientLightLevel { get; set; }
        public uint FogColor { get; set; }
        public Vector4 Shade { get; set; }
        public float ObjectYScaling { get; set; }
        public int TileCount { get; set; }
        public CompositedTexture DayWalls { get; init; }
        public CompositedTexture DayFloors => null;
        public CompositedTexture NightWalls => null;
        public CompositedTexture NightFloors => null;
        public int FirstLuminousIndex { set { } }
        public ISet<int> AnimatedTiles { get; } = new HashSet<int>();
        public bool HasBackSides { get; set; }
        public void DefineFloor(int id, ITexture texture) => Pictures.Add(($"floor {id}", texture));
        public void DefineWall(int id, ITexture texture, int x, int y, byte? transparentColour, bool isAlphaTested, byte? tint = null, bool isThing = false) => Pictures.Add(($"wall {id} {x} {y} {transparentColour} {isAlphaTested} {tint} {isThing}", texture));
        public void SetTile(int index, byte floorSubImage, byte ceilingSubImage, byte wallSubImage, int frame, EtmTileFlags flags) => Tiles[index] = $"{floorSubImage} {ceilingSubImage} {wallSubImage} {flags}";
        public void Dispose() { }
    }

    // ---------------------------------------------------------------------------------------------------------------- The program

    sealed class Program
    {
        public MouseGame Game { get; }
        public Etm Etm { get; } = new();
        public IModApplier Mods => Game.Exchange.Resolve<IModApplier>();
        public HdGraphics Switch { get; }
        public Program(string[] mods, bool isHd, string map = "Map.TorontoBegin 31 76", int memory = 3072)
        {
            HeadlessGame.Mods = ["Albion", .. mods];
            HeadlessGame.Settings = new TestSettings { Text = $"{{ \"ConfigVersion\": 1, \"User.Gameplay.HdMemory\": {memory}, \"User.Gameplay.HdGraphics\": {(isHd ? "true" : "false")} }}" };
            HeadlessGame.Full = true;
            try { Game = new MouseGame(map); }
            finally { HeadlessGame.Full = false; }
            Game.Exchange.Attach(Etm);
            Switch = Game.Exchange.AllSubscribers.OfType<HdGraphics>().First();
            V.Game.Ui.Transitions.InventoryChangLerpSeconds.Write(Game.Exchange.Resolve<UAlbion.Api.Settings.ISettings>(), 0); // The weight glides to its new value by the real clock
            Do($"new_game {map}");
            foreach (var name in new[] { "Drirr", "Sira" }) Do("add_party_member PartyMember." + name);
            var tom = Game.Game.State.GetSheet(Base.PartySheet.Tom).Inventory;
            ItemId[] things = [Base.Item.GreenHealingPotion, Base.Item.Torch, Base.Item.Sword];
            for (int i = 0; i < things.Length; i++) ((ItemSlot)tom.Slots[i + 1]).Set(things[i], 3);
            Game.Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Tom)));
            for (byte i = 0; i < 96; i++) Game.Raise(new NpcOffEvent(i));
            Game.Point((180, 120));
            for (int i = 0; i < 12; i++) { Game.Raise(new DismissMessageEvent()); Game.Frame(); }
        }

        public void Do(string e) { Raise(e); Game.Frames(3); }
        void Raise(string e) => _ = Game.Exchange.RaiseA(Event.Parse(e, out var error) ?? throw new FormatException(error), null);

        /// <summary>Until the pictures have been exchanged</summary>
        public int Wait()
        {
            int frames = 0;
            for (; frames < 6000 && (frames == 0 || Switch.IsWaiting); frames++) { Game.Frame(); if (Switch.IsWaiting) Thread.Sleep(5); }
            Assert.False(Switch.IsWaiting);
            return frames;
        }

        public int Toggle() { Game.Type(Key.F11); return Wait(); }

        public PictureStore Store => (PictureStore)Game.Exchange.Resolve<IPictureStore>();

        /// <summary>Until both sets are there. The threads need real time, and in a test the game runs ahead of them</summary>
        public void Prepare()
        {
            for (int i = 0; i < 3000 && (i < 45 || !Store.IsReady); i++) { Game.Frame(); if (i >= 45) Thread.Sleep(5); }
            Assert.True(Store.IsReady, Store.State);
        }

        /// <summary>Everything that is drawn: which picture, down to the last point, and where</summary>
        public List<string> Look(bool withPlaces = true)
        {
            foreach (var map in Game.Exchange.AllSubscribers.OfType<UAlbion.Game.Gui.AutomapScreen>().Distinct()) // Its symbols move
                typeof(UAlbion.Game.Gui.AutomapScreen).GetField("_time", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(map, 0f);
            Game.Frames(2);
            Game.Raise(new PostEngineUpdateEvent());
            Game.Raise(new LayoutEvent());
            Game.Raise(new PrepareFrameEvent());
            var result = new List<string>();
            foreach (var batch in Batches())
                foreach (var x in batch.Instances)
                    if (x.Size.X != 0 && x.Position.X < 1e6)
                        result.Add($"{Describe(batch.Key.Texture)} {(withPlaces ? FormattableString.Invariant($"at {x.Position.X:0.0} {x.Position.Y:0.0} {x.Size.X:0.00} x {x.Size.Y:0.00} part {x.TexPosition} {x.TexSize} {x.TexLayer} {batch.Key.Sampler}") : "")}");
            foreach (var layer in ConversationPlayer.Descendants((IComponent)Game.Exchange.Resolve<UAlbion.Game.State.ISceneManager>()).OfType<MockGameFactory.MockMapLayer>()) // It listens to nothing, so it isn't among the subscribers
                result.Add($"map in 2D: {Describe(layer.Tileset.Texture)} {layer.IsUnderlayActive} {layer.IsOverlayActive} {layer.HighlightIndex != null}");
            foreach (var map in Etm.Maps)
            {
                result.AddRange(map.Pictures.Select(x => $"map in 3D: {x.What} {Describe(x.Texture)}"));
                if (withPlaces) result.Add($"map in 3D: {Hash(MemoryMarshal.AsBytes(string.Join('\n', map.Tiles.OrderBy(x => x.Key)).AsSpan()))} {map.Shade} {map.Scale}");
            }

            if (Factory.Sky is MockGameFactory.MockSkybox { IsDisposed: false } sky) // Also behind another screen, where it mustn't be seen
                result.Add($"sky: {Describe(sky.Texture)} {sky.Placement} {sky.IsVisible}");
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        MockGameFactory Factory => (MockGameFactory)Game.Exchange.Resolve<IGameFactory>();
        public IEnumerable<MockSpriteBatch<SpriteInfo>> Batches() => Game.Exchange.AllSubscribers
            .Concat(ConversationPlayer.Descendants((IComponent)Game.Exchange.Resolve<IBatchManager<SpriteKey, SpriteInfo>>()))
            .OfType<MockSpriteBatch<SpriteInfo>>().Distinct();

        public string State => $"{Game.Game.Scene} {string.Join(" ", Game.Game.Windows.Select(x => x.GetType().Name))} {ModeTests.Modes(Game)} {Game.Exchange.Resolve<IMapManager>().Current?.MapId} {Game.Game.Party.Leader.GetPosition()} "
            + $"clock {Game.Exchange.Resolve<IClock>().IsRunning} chains {Game.Exchange.Resolve<IEventManager>().Contexts.Count}";
    }

    static readonly Dictionary<ITexture, string> Known = [];
    static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..10];
    static string Describe(ITexture texture)
    {
        if (texture == null) return "nothing";
        if (Known.TryGetValue(texture, out var known)) return known;
        var bytes = texture switch
        {
            IReadOnlyTexture<byte> x => x.PixelData.ToArray(),
            IReadOnlyTexture<uint> x => MemoryMarshal.AsBytes(x.PixelData).ToArray(),
            _ => []
        };
        var name = texture.Name.Contains("MenuBackground", StringComparison.Ordinal) ? "the picture of the menu" : $"{texture.Name} {Hash(bytes)}"; // One of several
        var text = $"{name} {texture.Width}x{texture.Height}x{texture.ArrayLayers} {texture.Regions.Count}";
        if (texture.Id is AssetId { Type: not AssetType.AutomapGfx }) Known[texture] = text; // Those are drawn again and again
        return text;
    }

    // ---------------------------------------------------------------------------------------------------------------- As if it had been started that way

    static readonly Dictionary<string, (string Map, Action<Program> Open)> Screens = new()
    {
        ["map in 2D"] = ("Map.TorontoBegin 31 76", _ => { }),
        ["open land"] = ("Map.Nakiridaani 120 120", _ => { }),
        ["town in 3D"] = ("Map.Jirinaar 45 54", _ => { }),
        ["cave in 3D"] = ("Map.HunterClanCellar 14 20", _ => { }),
        ["backpack"] = ("Map.TorontoBegin 31 76", x => x.Do("inv:open PartyMember.Tom")),
        ["backpack in 3D"] = ("Map.Jirinaar 45 54", x => x.Do("inv:open PartyMember.Tom")),
        ["shop"] = ("Map.Jirinaar 45 54", x => x.Do("inv:merchant Merchant.Wania PartyMember.Tom 100")),
        ["chest"] = ("Map.Jirinaar 45 54", x => x.Do("chest Chest.Unknown1_Empty Item.Pistol 0 255 255")),
        ["door"] = ("Map.Jirinaar 45 54", x => x.Do("door Door.HClan_HunterClanKey Item.HunterClanKey 100 255 255")),
        ["fight"] = ("Map.Jirinaar 45 54", x => { x.Game.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)); x.Game.Frames(8); }),
        ["talk"] = ("Map.TorontoBegin 31 76", x => { x.Do("change_language PartyMember.Tom Celtic SetToMaximum"); x.Do("start_dialogue NpcSheet.Riko"); x.Game.Frames(8); }),
        ["map of the dungeon"] = ("Map.Jirinaar 45 54", x => x.Do("show_automap")),
        ["picture"] = ("Map.TorontoBegin 31 76", x => x.Do("show_pic Picture.ScoutShip 0 0")),
        ["main menu"] = ("Map.TorontoBegin 31 76", x => x.Do("push_scene MainMenu")),
        ["main menu over 3D"] = ("Map.Jirinaar 45 54", x => x.Do("push_scene MainMenu")),
        ["extras"] = ("Map.Jirinaar 45 54", x => x.Do("extras")),
        ["menu of a portrait"] = ("Map.Jirinaar 45 54", x => { x.Game.Point((18, 215)); x.Game.Click(MouseButton.Right); x.Game.Frames(4); }),
        ["menu of the map"] = ("Map.TorontoBegin 31 76", x => { x.Game.Point((180, 90)); x.Game.Click(MouseButton.Right); x.Game.Frames(4); }),
        ["message"] = ("Map.TorontoBegin 31 76", x => x.Game.Raise(new ShowMessageEvent(Base.SystemText.InvMsg_ThisIsAVitalItem))),
        ["question"] = ("Map.TorontoBegin 31 76", x => _ = x.Game.Exchange.RaiseQueryA(new YesNoPromptEvent(new StringId(Base.SystemText.InvMsg_ReallyThrowThisItemAway)), null)),
        ["thing in the hand"] = ("Map.TorontoBegin 31 76", x => { x.Do("inv:open PartyMember.Tom"); x.Game.Raise(new InventoryPickupEvent(1, new InventoryId((PartyMemberId)Base.PartyMember.Tom), (ItemSlotId)3)); x.Game.Frames(3); }),
    };

    public static TheoryData<string> ScreenNames => new(Screens.Keys);

    static Program Open(string screen, string[] mods, bool isHd)
    {
        var (map, open) = Screens[screen];
        var program = new Program(mods, isHd, map);
        open(program);
        Settle(program);
        return program;
    }

    // The sign and a message at the bottom disappear, the menus stand still, and the clock doesn't move anybody. One program may have run longer than the other: until the threads had both sets
    static void Settle(Program program) { program.Game.Raise(new SetCursorPositionEvent(960, 400)); program.Game.Frames(330); }

    static void AssertSame(List<string> expected, List<string> actual, string what)
    {
        var (missing, wrong) = (expected.Except(actual).ToList(), actual.Except(expected).ToList());
        Assert.True(missing.Count + wrong.Count == 0, $"{what}: {wrong.Count} wrong, e.g.\n{string.Join("\n", wrong.Take(5))}\ninstead of\n{string.Join("\n", missing.Take(5))}");
    }

    [HdTheory]
    [MemberData(nameof(ScreenNames))]
    public void SwitchedIsAsStarted(string screen)
    {
        var hd = Open(screen, HdMods, true);
        Assert.True(hd.Mods.IsHd);
        var (inHd, state) = (hd.Look(), hd.State);
        hd.Toggle();
        Assert.False(hd.Mods.IsHd);
        var atOnce = Pictures(hd);
        Settle(hd);
        var switchedOff = hd.Look();
        AssertSame(Pictures(hd), atOnce, $"{screen}, at once"); // And not only when something else has made it draw again
        Assert.Equal(state, hd.State);
        Assert.NotEqual(inHd, switchedOff);
        AssertSame(Open(screen, HdMods, false).Look(), switchedOff, $"{screen}, switched off and started that way");
        if (screen != "extras") // There it has one line less
            AssertSame(Open(screen, [], true).Look(), switchedOff, $"{screen}, switched off and never heard of HD");
        hd.Toggle();
        Assert.True(hd.Mods.IsHd);
        atOnce = Pictures(hd);
        Settle(hd);
        AssertSame(Pictures(hd), atOnce, $"{screen}, at once with HD");
        AssertSame(inHd, hd.Look(), $"{screen}, there and back");
        Assert.Equal(state, hd.State);
        Assert.Empty(hd.Game.Game.Observer.Errors);

        var original = Open(screen, HdMods, false);
        original.Toggle();
        Settle(original);
        AssertSame(inHd, original.Look(), $"{screen}, switched on and started that way");
    }

    /// <summary>Only the pictures. The letters belong to the sign, and to messages that go by themselves</summary>
    static List<string> Pictures(Program program) => program.Look(false).Where(x => !x.StartsWith("Font", StringComparison.Ordinal)).Distinct().ToList();

    /// <summary>Between two movements of the mouse the pointer is only drawn again if it is told so</summary>
    [HdFact]
    public void ThePointerDoesNotWaitForTheMouse()
    {
        var program = new Program(HdMods, true);
        program.Game.Raise(new PrepareFrameEvent());
        ITexture pointer() => program.Batches().Single(x => x.Key.RenderOrder == DrawLayer.Cursor && x.Instances.Length > 0 && x.Instances[0].Size.X != 0).Key.Texture;
        var before = pointer();
        program.Mods.SwitchHd(false);
        program.Game.Raise(new PicturesChangedEvent());
        program.Game.Raise(new PrepareFrameEvent());
        Assert.NotSame(before, pointer());
        Assert.Equal(before.LogicalSize(), pointer().LogicalSize());
        Assert.True(before.Width > pointer().Width);
    }

    /// <summary>Which of its layers are shown, the mark, and the moment of the moving tiles</summary>
    [HdFact]
    public void TheMapIn2DStaysAsItIs()
    {
        var program = new Program(HdMods, true);
        MockGameFactory.MockMapLayer layer() => ConversationPlayer.Descendants((IComponent)program.Game.Exchange.Resolve<UAlbion.Game.State.ISceneManager>()).OfType<MockGameFactory.MockMapLayer>().Single();
        program.Game.Raise(new ToggleUnderlayEvent());
        program.Game.Raise(new StopClockEvent());
        program.Game.Frames(2);
        var before = layer();
        Assert.True(before.FrameNumber > 0 && before.HighlightIndex != null);
        program.Toggle();
        Assert.NotSame(before, layer());
        Assert.Equal((before.IsUnderlayActive, before.IsOverlayActive, before.FrameNumber, before.HighlightIndex, before.DebugFlags), (layer().IsUnderlayActive, layer().IsOverlayActive, layer().FrameNumber, layer().HighlightIndex, layer().DebugFlags));
    }

    /// <summary>Whether somebody can stand in front of a thing depends on its lowest corner. In a mod with HD tiles it may be another one than
    /// in the original, and then the party would stand elsewhere and a saved game would be another one</summary>
    [GameDataFact]
    public void TheGroundIsTheSameWithTilesThatAreFull()
    {
        const string map = "Map.TorontoBegin 31 76";
        string look(Program program)
        {
            var ground = program.Game.Exchange.Resolve<UAlbion.Game.Entities.Map2D.IGround2D>();
            return string.Concat(from y in Enumerable.Range(0, ground.Height + 1) from x in Enumerable.Range(0, ground.Width + 1) from right in new[] { false, true } select ground.CanPassInFront(x, y, right) ? '1' : '0');
        }

        var expected = look(new Program([], true, map));
        Assert.Contains('1', expected);
        BuildMod(map);
        var program = new Program([MadeUp], true, map);
        Assert.True(program.Mods.IsHd); // Because the mod says so, not because of its name
        Assert.Contains(program.Look(false), x => x.StartsWith("map in 2D", StringComparison.Ordinal));
        Assert.NotEqual(new Program([], true, map).Look(false).Single(x => x.StartsWith("map in 2D", StringComparison.Ordinal)), program.Look(false).Single(x => x.StartsWith("map in 2D", StringComparison.Ordinal)));
        Assert.Equal(expected, look(program));
    }

    /// <summary>An HD picture with fewer parts than that of the original would end the game as soon as somebody asks for one of the others</summary>
    [GameDataFact]
    public void WithTooFewPartsTheOriginalStandsIn()
    {
        const string map = "Map.TorontoBegin 31 76";
        BuildMod(map, 30);
        var program = new Program([MadeUp], false, map);
        program.Toggle();
        Assert.True(program.Mods.IsHd);
        static string ground(Program x) => x.Look(false).Single(y => y.StartsWith("map in 2D", StringComparison.Ordinal));
        Assert.Equal(ground(new Program([], true, map)), ground(program));
        Assert.Contains("parts", Assert.Single(program.Game.Game.Observer.Errors, x => x.Contains("HD picture", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    /// <summary>None of our tiles and none of the walls, floors and pictures of people is taken for one that misses parts</summary>
    [HdFact]
    public void AllOfOursHaveTheirParts()
    {
        var program = new Program(HdMods, true);
        int seen = 0;
        foreach (var type in new[] { AssetType.TilesetGfx, AssetType.Wall, AssetType.Floor, AssetType.Portrait, AssetType.PartyLargeGfx })
            foreach (var part in AssetMapping.Global.EnumerateAssetsOfType(type).Where(program.Mods.IsInHd).ToList().Chunk(20))
                seen += program.Mods.ReadPictures(true, part, false, CancellationToken.None).Result.Count;
        Assert.True(seen > 100, $"{seen}");
        Assert.False(program.Mods.HasDamaged);
    }

    /// <summary>The list of one mod is damaged: its pictures are those of the original, those of the other mods are there, and the game goes on</summary>
    [HdFact]
    public void ADamagedListOnlyCostsItsOwnPictures()
    {
        HidingFileSystem.IsDamaged = x => x.Replace('\\', '/').EndsWith("HD_3dWalls/assets.json", StringComparison.OrdinalIgnoreCase);
        try
        {
            var program = new Program(HdMods, false, "Map.Jirinaar 45 54");
            program.Prepare();
            program.Toggle();
            Assert.True(program.Mods.IsHd);
            Assert.DoesNotContain(AssetMapping.Global.EnumerateAssetsOfType(AssetType.Wall), program.Mods.IsInHd);
            Assert.Contains(AssetMapping.Global.EnumerateAssetsOfType(AssetType.Floor), program.Mods.IsInHd);
            Assert.Single(program.Game.Game.Observer.Errors, x => x.Contains("HD_3dWalls", StringComparison.Ordinal));
        }
        finally { HidingFileSystem.IsDamaged = null; }
    }

    /// <summary>Smooth and sharp textures are other walls, also in the store</summary>
    [HdFact]
    public void SmoothWallsAreOtherWalls()
    {
        var program = new Program(HdMods, true, "Map.Jirinaar 45 54");
        program.Prepare();
        Assert.False(program.Etm.Maps.Single().IsSmooth);
        foreach (bool isSmooth in new[] { true, false })
        {
            V.Game.Graphics.SmoothDungeonTextures.Write(program.Game.Exchange.Resolve<UAlbion.Api.Settings.ISettings>(), isSmooth);
            program.Do("load_map Map.TorontoBegin");
            program.Do("load_map Map.Jirinaar");
            for (int i = 0; i < 2; i++)
            {
                Assert.Equal(isSmooth, program.Etm.Maps.Single().IsSmooth);
                program.Prepare();
                program.Toggle();
            }
        }
    }

    /// <summary>What was being read when the party left the map, and may be damaged, isn't waited for</summary>
    [HdFact]
    public void AReadingOfDamagedOnesEndsWithTheMap()
    {
        var field = typeof(PictureStore).GetField("_reading", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        HidingFileSystem.IsDamaged = x => { if (x.Contains("HD_Tiles2D", StringComparison.Ordinal)) Thread.Sleep(20); return x.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && x.Contains("HD_3d", StringComparison.Ordinal); };
        try
        {
            var program = new Program(HdMods, true, "Map.Jirinaar 45 54");
            for (int i = 0; i < 2000 && !(field.GetValue(program.Store) != null && program.Mods.HasDamaged); i++) program.Game.Frame();
            var reading = field.GetValue(program.Store);
            Assert.NotNull(reading);
            Assert.True(program.Mods.HasDamaged);
            program.Game.Raise(new UnloadMapEvent());
            Assert.NotSame(reading, field.GetValue(program.Store)); // Its threads may still note one or the other, that counts for the next map
        }
        finally { HidingFileSystem.IsDamaged = null; }
    }

    /// <summary>A picture that a language has is another one in the next language, in both sets</summary>
    [Fact]
    public void ThePicturesOfALanguageGoWithIt()
    {
        AssetId two = new(AssetType.CoreGfx, 1), one = new(AssetType.CoreGfx, 2);
        var node = new UAlbion.Config.AssetNode(two);
        var cache = new UAlbion.Game.Assets.AssetCache();
        var exchange = new EventExchange();
        exchange.Attach(cache);
        void fill()
        {
            cache.Add(two, null, "shown", node);
            cache.AddOther(new AssetLoadResult(two, "other", node));
            cache.Add(two, "GERMAN", "in German", node);
            cache.Add(one, "GERMAN", "in German, only one", node);
        }

        fill();
        cache.Exchange(x => x == two);
        Assert.Equal(("other", "shown"), (cache.Get(two, null).Asset, cache.GetOther(two).Asset));
        Assert.Null(cache.Get(two, "GERMAN")); // Nobody knows which set that is from
        Assert.NotNull(cache.Get(one, "GERMAN"));

        fill();
        exchange.Raise(new ReloadTextsEvent(new HashSet<AssetId> { two }), null);
        Assert.Null(cache.Get(two, null));
        Assert.Null(cache.GetOther(two));
    }

    /// <summary>The window of a question has a frame, the names in a talk have a background</summary>
    [GameDataTheory]
    [InlineData("question", "DialogFrame ")]
    [InlineData("talk", "Background ")]
    public void FramesAndBackgroundsToo(string screen, string name)
    {
        BuildMod(Screens[screen].Map);
        List<string> look(Program x) => Pictures(x).Where(y => y.StartsWith(name, StringComparison.Ordinal)).ToList();
        var program = Open(screen, [MadeUp], true);
        var on = look(program);
        Assert.NotEmpty(on);
        program.Toggle();
        var off = look(program); // At once
        Assert.Empty(on.Intersect(off));
        Assert.Equal(look(Open(screen, [MadeUp], false)), off);
        program.Toggle();
        Assert.Equal(on, look(program));
    }

    /// <summary>What a mod says about a picture only counts together with that picture</summary>
    [HdFact]
    public void ItsNotesGoWithIt()
    {
        var program = new Program(HdMods, true);
        float scale() => program.Mods.GetAssetProperty((AssetId)(SpriteId)Base.Portrait.Tom, UAlbion.Config.Properties.AssetProps.LogicalScale);
        Assert.Equal(4, scale());
        Assert.True(program.Mods.GetAssetInfo((AssetId)(SpriteId)Base.Portrait.Tom).Filename.Contains("Portraits", StringComparison.Ordinal));
        program.Toggle();
        Assert.NotEqual(4, scale());
        Assert.False(program.Mods.GetAssetInfo((AssetId)(SpriteId)Base.Portrait.Tom).Filename.Contains("Assets/Portraits", StringComparison.Ordinal));
    }

    /// <summary>Switched in one screen, then back to the one behind it</summary>
    [HdTheory]
    [InlineData("backpack")]
    [InlineData("backpack in 3D")]
    [InlineData("shop")]
    [InlineData("map of the dungeon")]
    [InlineData("main menu")]
    [InlineData("main menu over 3D")]
    [InlineData("fight")]
    public void TheScreenBehindIsExchangedToo(string screen)
    {
        List<string> Play(Program program, bool toggles)
        {
            if (toggles) program.Toggle();
            switch (screen)
            {
                case "fight": program.Game.Raise(new EndCombatEvent(CombatResult.Retreat)); break;
                case "map of the dungeon": program.Do("show_automap"); break;
                case var x when x.StartsWith("main menu", StringComparison.Ordinal): program.Do("pop_scene"); break;
                default: program.Game.Raise(new InventoryCloseEvent()); break;
            }

            Settle(program);
            return program.Look();
        }

        foreach (bool isHd in new[] { true, false })
            AssertSame(Play(Open(screen, HdMods, !isHd), false), Play(Open(screen, HdMods, isHd), true), $"{screen}, begun {(isHd ? "with" : "without")} HD");
    }

    // ---------------------------------------------------------------------------------------------------------------- The key, the setting, the sign

    [HdFact]
    public void ASecondPressTurnsRoundAndNothingQueues()
    {
        var program = new Program(HdMods, true, "Map.Jirinaar 45 54");
        var changes = new List<bool>();
        program.Game.Exchange.Attach(new AdHocComponent("changes", x => x.On<PicturesChangedEvent>(_ => changes.Add(program.Mods.IsHd))));

        // Switched off and at once on again
        program.Game.Type(Key.F11);
        program.Game.Type(Key.F11);
        program.Wait();
        program.Game.Frames(30);
        Assert.True(program.Mods.IsHd);
        Assert.True(changes.Count is 0 or 2, $"{changes.Count}");

        // Many times. The last one counts, and nothing comes afterwards
        changes.Clear();
        for (int i = 0; i < 21; i++) program.Game.Raise(new ToggleHdGraphicsEvent());
        program.Wait();
        program.Game.Frames(60);
        Assert.Equal([false], changes);

        // Held down: Windows says it thirty times in a second
        changes.Clear();
        int presses = 0;
        program.Game.Exchange.Attach(new AdHocComponent("presses", x => x.On<ToggleHdGraphicsEvent>(_ => presses++)));
        program.Game.Type(Key.F11, repeats: 40);
        Assert.Equal(1, presses);
        program.Wait();
        program.Game.Frames(60);
        Assert.Equal([true], changes);
    }

    [HdFact]
    public void TheSettingIsKept()
    {
        var program = new Program(HdMods, true);
        var settings = HeadlessGame.Settings;
        program.Game.Type(Key.F11);
        Assert.Contains("HdGraphics\": false", settings.Text.Replace("\":f", "\": f", StringComparison.Ordinal), StringComparison.Ordinal); // At once, not only when the pictures are there
        program.Wait();
        Assert.False(new HeadlessGame(true).Exchange.Resolve<IModApplier>().IsHd);
        program.Toggle();
        Assert.True(new HeadlessGame(true).Exchange.Resolve<IModApplier>().IsHd);
    }

    [GameDataFact]
    public void WithoutHdPicturesThereIsNoLineAndNoKey()
    {
        var program = new Program([], true);
        program.Game.Type(Key.F11);
        program.Game.Frames(5);
        Assert.True(V.User.Gameplay.HdGraphics.Read(program.Game.Exchange.Resolve<UAlbion.Api.Settings.ISettings>()));
        Assert.Equal((0, 0), (CountLines(program, new OptionsMenu()), CountLines(program, new ExtrasMenu())));
    }

    static readonly string[] LineTexts = ["HD graphics", "HD-Grafik"];
    static readonly System.Reflection.FieldInfo Source = typeof(UAlbion.Game.Gui.Text.UiText).GetField("_source", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
    static string TextOf(IComponent button) => string.Concat(ConversationPlayer.Descendants(button).OfType<UAlbion.Game.Gui.Text.UiText>().SelectMany(x => ((UAlbion.Game.Text.IText)Source.GetValue(x))!.GetBlocks()).Select(x => x.Text));
    static List<string> Lines(IComponent menu) => ConversationPlayer.Descendants(menu).OfType<Button>()
        .Select(TextOf)
        .Where(x => LineTexts.Any(y => x.Contains(y, StringComparison.Ordinal))).ToList();

    static int CountLines(Program program, Component menu)
    {
        program.Game.Exchange.Attach(menu);
        program.Game.Frames(2);
        int result = Lines(menu).Count;
        menu.Remove();
        return result;
    }

    /// <summary>In both menus the line says what is wanted, also after F11 there, and a click on it does the same as the key</summary>
    [HdTheory]
    [InlineData(typeof(OptionsMenu))]
    [InlineData(typeof(ExtrasMenu))]
    public void TheLineInTheMenus(Type type)
    {
        var program = new Program(HdMods, true);
        var menu = (Component)Activator.CreateInstance(type);
        program.Game.Exchange.Attach(menu);
        program.Game.Frames(2);
        var on = Assert.Single(Lines(menu));
        program.Toggle();
        program.Game.Frames(2);
        var off = Assert.Single(Lines(menu));
        Assert.NotEqual(on, off);
        var place = program.Game.Find(x => x is Button b && LineTexts.Any(z => TextOf(b).Contains(z, StringComparison.Ordinal)));
        program.Game.Point(place);
        program.Game.Click();
        program.Wait();
        program.Game.Frames(2);
        Assert.True(program.Mods.IsHd);
        Assert.Equal(on, Assert.Single(Lines(menu)));
    }

    /// <summary>With one line more both menus still fit onto the screen, and the text into its line, in all languages. The sign as well</summary>
    [HdFact]
    public void ThereIsRoomForTheLine()
    {
        var program = new Program(HdMods, true);
        var wrong = new List<string>();
        int seen = 0;
        foreach (var language in program.Mods.AvailableLanguages)
        {
            program.Game.Raise(new SetLanguageEvent(language.Id));
            foreach (var menu in new Component[] { new OptionsMenu(), new ExtrasMenu() })
            {
                program.Game.Exchange.Attach(menu);
                program.Game.Raise(new ToggleHdGraphicsEvent());
                program.Game.Frames(2);
                for (int i = 0; i < 3; i++) program.Game.Raise(new LayoutEvent());
                var root = program.Game.Exchange.Resolve<UAlbion.Game.Gui.ILayoutManager>().GetLayout();
                foreach (var part in root.DepthFirstSearch(x => x.Children.Count == 0 && x.Element is not UiBlocker && x.Extents.Width > 0 && x.Extents.Height > 0))
                {
                    seen++;
                    var frame = part.Ancestors.FirstOrDefault(x => x.Element is DialogFrame) ?? root;
                    var (inner, outer) = (part.Extents, frame.Extents);
                    if (inner.X < outer.X || inner.Y < outer.Y || inner.Right > outer.Right || inner.Bottom > outer.Bottom || outer.Y < 0 || outer.Bottom > 240)
                        wrong.Add($"{language.Id} {menu.GetType().Name}: {part.Element} {inner} in {outer}");
                }

                program.Wait();
                menu.Remove();
            }
        }

        Assert.True(seen > 50, $"{seen}");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Distinct().Take(8)));
    }

    /// <summary>During the intro nothing is exchanged, afterwards at once</summary>
    [HdFact]
    public void AFilmIsNotDisturbed()
    {
        var program = new Program(HdMods, true);
        program.Game.Raise(new PlayFilmEvent(Base.Video.Intro));
        program.Game.Frames(3);
        if (!program.Game.Exchange.Resolve<IVideoManager>().IsFilmRunning) return; // Not every copy of the game has the films
        program.Game.Type(Key.F11);
        program.Game.Frames(30);
        Assert.Equal((true, false), (program.Mods.IsHd, program.Switch.IsWaiting));
        program.Game.Raise(new SkipFilmEvent());
        program.Wait();
        program.Game.Frames(3);
        Assert.False(program.Mods.IsHd);
    }

    // ---------------------------------------------------------------------------------------------------------------- Nothing else is different

    /// <summary>The same way in both states, and with the switch in the middle of it: the same place, the same saved game</summary>
    [HdTheory]
    [InlineData("Map.TorontoBegin 31 76")]
    [InlineData("Map.Jirinaar 45 54")]
    public void ASavedGameIsTheSame(string map)
    {
        var pauses = new List<int>(); // How long it takes is another question. So the game without HD stands still for as many pictures
        byte[] Play(string[] mods, bool isHd, bool toggles, bool waits = false)
        {
            HeadlessGame.Random = () => new SameChance();
            var program = new Program(mods, isHd, map);
            var folder = Path.Combine(HeadlessGame.SettingsDir, "hd-saves");
            Directory.CreateDirectory(folder);
            program.Game.Exchange.Resolve<IPathResolver>().RegisterPath("SAVES", folder);
            if (toggles) pauses.Clear();
            Key[] keys = [Key.D, Key.S, Key.A, Key.W, Key.D];
            for (int i = 0; i < keys.Length; i++)
            {
                program.Game.Hold(keys[i], 12);
                if (toggles) pauses.Add(program.Toggle());
                else if (waits)
                {
                    program.Game.Type(Key.F11); // Does nothing without HD
                    program.Game.Frames(pauses[i]);
                }
            }

            for (int i = 0; i < 30; i++) { program.Game.Raise(new DismissMessageEvent()); program.Game.Raise(new RespondEvent(1)); program.Game.Frame(); }
            Assert.True(program.Game.Game.State.CanSave);
            program.Game.Raise(new SetTimeEvent { Time = UAlbion.Formats.Assets.Save.SavedGame.Epoch.AddDays(1) }); // How long the switch took is another question
            program.Game.Raise(new SaveGameEvent(55, "x"));
            program.Game.Frames(2);
            return File.ReadAllBytes(Path.Combine(folder, "SAVE.055"));
        }

        var expected = Play([], true, false);
        Assert.Equal(expected, Play([], true, false)); // The random numbers are always the same here
        foreach (var (isHd, toggles) in new[] { (true, false), (false, false), (true, true), (false, true) })
        {
            var actual = Play(HdMods, isHd, toggles);
            if (toggles) expected = Play([], true, false, true);
            Assert.Equal(expected.Length, actual.Length);
            var wrong = Enumerable.Range(0, expected.Length).Where(x => expected[x] != actual[x]).ToList();
            Assert.True(wrong.Count == 0, $"HD {isHd}, switched {toggles}: {wrong.Count} others, at {string.Join(" ", wrong.Take(10))}");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- Memory and files

    /// <summary>All textures that anybody has: drawn, in the cache, in a list of what is drawn</summary>
    static List<string> FindHd(Program program)
    {
        var cache = program.Mods.GetType().GetField("_assetCache", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(program.Mods);
        var entries = new[] { "_cache", "_others" }.SelectMany(x => ((System.Collections.IEnumerable)cache.GetType().GetField(x, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(cache))!.Cast<object>());
        var result = new List<string>();
        foreach (var pair in entries)
        {
            var id = (AssetId)pair.GetType().GetProperty("Key")!.GetValue(pair);
            var entry = pair.GetType().GetProperty("Value")!.GetValue(pair);
            var asset = (entry.GetType().GetField("Strong")!.GetValue(entry) as AssetLoadResult)?.Asset;
            var texture = asset as ITexture ?? (asset as Formats.Assets.Maps.ITileGraphics)?.Texture;
            if (texture != null && texture.LogicalSize() != new Vector2(texture.Regions[0].Width, texture.Regions[0].Height))
                result.Add($"cache: {id}");
        }

        return result;
    }

    /// <summary>With HdMemory 0, as somebody may want it who has little of it</summary>
    [HdFact]
    public void NothingOfItStaysInTheMemory()
    {
        var program = new Program(HdMods, true, "Map.Jirinaar 45 54", 0);
        var held = Remember(program);
        Assert.True(held.Count > 20, $"{held.Count}");
        for (int i = 0; i < 9; i++) program.Toggle();
        Assert.False(program.Mods.IsHd);
        program.Game.Frames(60);
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        Assert.Empty(FindHd(program));
        Assert.Equal([], held.Where(x => x.Picture.TryGetTarget(out _)).Select(x => x.Name));
        GC.KeepAlive(program);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static List<(string Name, WeakReference<ITexture> Picture)> Remember(Program program)
    {
        var assets = program.Game.Exchange.Resolve<IAssetManager>();
        var textures = program.Batches().Select(x => x.Key.Texture).Concat(program.Etm.Maps.SelectMany(x => x.Pictures).Select(x => x.Texture)).Where(x => x?.Id != null && program.Mods.IsInHd(AssetId.FromUInt32(x.Id.ToUInt32()))).Distinct().ToList();
        Known.Clear();
        GC.KeepAlive(assets);
        return textures.Select(x => (x.Name, new WeakReference<ITexture>(x))).ToList();
    }

    static HashSet<string> Watch()
    {
        var opened = new HashSet<string>();
        HeadlessGame.IsHidden = x => { if (x.Contains("HD_", StringComparison.Ordinal) && x.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) lock (opened) opened.Add(x); return false; };
        return opened;
    }

    /// <summary>As many pictures as possible stay in the memory, so that the switch is quick. When both sets are there, F11 exchanges them before the next picture of the game</summary>
    [HdTheory]
    [InlineData("map in 2D", true)]
    [InlineData("town in 3D", true)]
    [InlineData("town in 3D", false)]
    [InlineData("backpack in 3D", true)]
    [InlineData("fight", false)]
    public void WhenBothSetsAreThereItIsDoneAtOnce(string screen, bool isHd)
    {
        var opened = Watch();
        var program = Open(screen, HdMods, isHd);
        program.Prepare();
        program.Game.Frames(60);
        int made = program.Etm.Made;
        var textures = new HashSet<ITexture>();
        opened.Clear();
        for (int i = 0; i < 200; i++)
        {
            program.Game.Raise(new ToggleHdGraphicsEvent());
            program.Game.Frame();
            Assert.Equal(isHd ^ i % 2 == 0, program.Mods.IsHd);
            Assert.False(program.Switch.IsWaiting);
            if (i is >= 10 and < 20) textures.UnionWith(TexturesOf(program));
            if (i >= 190) Assert.Empty(TexturesOf(program).Except(textures)); // Always the same ones, nothing new
        }

        Assert.Empty(opened); // Not one file
        Assert.Equal(made, program.Etm.Made); // And no wall was put together again
        Assert.Empty(program.Game.Game.Observer.Errors);
    }

    static IEnumerable<ITexture> TexturesOf(Program program) => program.Batches().Where(x => x.Instances.Length > 0 && x.Key.Texture.Id is AssetId id && !id.IsNone).Select(x => x.Key.Texture).Concat(program.Etm.Maps.SelectMany(x => x.Pictures).Select(x => x.Texture));

    /// <summary>The game begins without HD, then the pictures come all the same, but quietly: a moment after the map, and not at the start of the program</summary>
    [HdFact]
    public void TheFirstPressIsQuickToo()
    {
        var opened = Watch();
        var program = new Program(HdMods, false, "Map.Jirinaar 45 54");
        program.Game.Raise(new LoadMapEvent(Base.Map.Jirinaar));
        opened.Clear();
        program.Game.Frames(20); // Less than a second
        Assert.Empty(opened);
        program.Prepare();
        Assert.NotEmpty(opened);
        Assert.False(program.Mods.IsHd);
        opened.Clear();
        Assert.Equal(1, program.Toggle());
        Assert.True(program.Mods.IsHd);
        Assert.Empty(opened);
    }

    /// <summary>Whatever was ready was so for the map before</summary>
    [HdFact]
    public void IsNotReadyOnTheNextMapBeforeItIs()
    {
        var program = new Program(HdMods, true, "Map.Jirinaar 45 54");
        program.Prepare();
        program.Game.Raise(new LoadMapEvent(Base.Map.TorontoBegin));
        Assert.False(program.Store.IsReady);
        Assert.False(program.Switch.IsReady);
        program.Prepare();
    }

    /// <summary>Something changes on the map while the other walls aren't shown</summary>
    [HdFact]
    public void WhatHasChangedIsRightInBothSets()
    {
        List<string> play(bool isHd, bool toggles)
        {
            var program = new Program(HdMods, isHd, "Map.Jirinaar 45 54");
            program.Prepare();
            var before = string.Join(' ', program.Etm.Maps.Single().Tiles.OrderBy(x => x.Key));
            if (toggles) program.Toggle();
            program.Do("change_icon 44 54 AbsTemp Wall 101");
            program.Do("change_icon 46 53 AbsTemp Floor 2");
            program.Game.Frames(3);
            Assert.NotEqual(before, string.Join(' ', program.Etm.Maps.Single().Tiles.OrderBy(x => x.Key)));
            if (toggles) program.Toggle();
            Settle(program);
            return program.Look();
        }

        foreach (bool isHd in new[] { true, false })
            AssertSame(play(isHd, false), play(isHd, true), $"HD {isHd}");
    }

    /// <summary>Whoever goes about on the map wants to fight, so his pictures are there before the fight begins</summary>
    [HdFact]
    public void ThoseOfAFightAreThereBefore()
    {
        var program = new Program(HdMods, false, "Map.Jirinaar 45 54");
        var assets = program.Game.Exchange.Resolve<IAssetManager>();
        foreach (var map in new[] { Base.Map.HunterClanCellar, Base.Map.Drinno, Base.Map.Nakiridaani })
        {
            var e = new PicturesInUseEvent { IsAnnounced = true };
            program.Do($"load_map Map.{map}");
            program.Game.Raise(e);
            bool hasMonsters = ((Formats.Assets.Maps.BaseMapData)assets.LoadMap(map)).Npcs.Any(x => x is { Id: { Type: AssetType.MonsterGroup, IsNone: false } } && assets.LoadMonsterGroup((MonsterGroupId)x.Id)?.Grid.Any(y => !y.IsNone) == true);
            Assert.Equal(hasMonsters, e.Ids.Any(x => AssetId.FromUInt32(x.ToUInt32()).Type == AssetType.MonsterGfx));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- The ceiling

    static readonly string[] Tour = ["Jirinaar", "TorontoBegin", "HunterClanCellar", "Nakiridaani", "JirinaarTownHall"];

    /// <returns>Behind each map: the numbers of those whose pictures are there</returns>
    static List<List<int>> Travel(Program program)
    {
        var result = new List<List<int>>();
        foreach (var map in Tour)
        {
            program.Do($"load_map Map.{map}");
            for (int i = 0; i < 3; i++) { program.Game.Raise(new DismissMessageEvent()); program.Game.Frame(); }
            program.Prepare();
            result.Add(PicturesOf(program).Select(x => (int)x.GetType().GetField("Visit")!.GetValue(x)!).Distinct().Order().ToList());
        }

        return result;
    }

    static IEnumerable<object> PicturesOf(Program program) =>
        ((System.Collections.IDictionary)typeof(PictureStore).GetField("_pictures", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(program.Store)!).Values.Cast<object>();

    /// <summary>Former maps stay as long as there is room, then the oldest one goes first. The map that is there stays in both sets</summary>
    [HdFact]
    public void TheOldestGoFirst()
    {
        var program = new Program(HdMods, true);
        PictureStore.MemoryOfProgram = () => (500L << 20) + BytesOf(program); // The program without its pictures, and the pictures
        var all = Travel(program);
        Assert.True(all[^1].Count > 3, string.Join(" ", all[^1]));

        int most = (int)((BytesOf(program) >> 20) * 3 / 4); // Not enough for all of them
        Assert.True(most > 20, $"{most} MB");
        program = new Program(HdMods, true, memory: 500 + most);
        var some = Travel(program);
        for (int i = 0; i < Tour.Length; i++)
            Assert.Equal(all[i].Where(x => x >= some[i][0]), some[i]); // The newest ones, without a gap
        Assert.Contains(some.Zip(all), x => x.First.Count > 1 && x.First.Count < x.Second.Count); // Only as many as needed, not all of the former ones at once
        Assert.True(some[^1].Count < all[^1].Count);
        Assert.True((500L << 20) + BytesOf(program) <= (500L + most) << 20, $"{BytesOf(program) >> 20} MB of {most}");
        Assert.Equal(1, program.Toggle()); // At once here as well
        Assert.False(program.Mods.IsHd);
    }

    /// <summary>A graphics card that is told what to keep, and that takes its time</summary>
    sealed class Card(long capacity) : ServiceComponent<ICardPictures>, ICardPictures
    {
        public HashSet<ITexture> Kept { get; } = [];
        public bool IsSlow { get; set; }
        public void Keep(ITexture texture) => Kept.Add(texture);
        public void Forget(ITexture texture) => Kept.Remove(texture);
        public bool IsThere(ITexture texture) => !IsSlow;
        public long Capacity => capacity;
    }

    [HdFact]
    public void TheGraphicsCardKeepsBothSetsButNeverMoreThanHalfOfItIsUsed()
    {
        static IEnumerable<ITexture> shown(Program x) => x.Batches().Where(y => y.Instances.Length > 0 && y.Key.Texture.Id is AssetId id && !id.IsNone && x.Mods.IsInHd(id)).Select(y => y.Key.Texture);
        var program = new Program(HdMods, true, "Map.HunterClanCellar 14 20");
        var card = new Card(16L << 30) { IsSlow = true };
        program.Game.Exchange.Attach(card);
        program.Do("new_game Map.HunterClanCellar 14 20");
        for (int i = 0; i < 400 && !program.Store.State.StartsWith("sending", StringComparison.Ordinal); i++) { program.Game.Frame(); Thread.Sleep(5); }
        Assert.False(program.Store.IsReady); // Everything has been read, but not sent
        card.IsSlow = false;
        program.Prepare();
        for (int i = 0; i < 2; i++) // The bar at the bottom still has its picture of the game before, until the first switch
        {
            program.Toggle();
            program.Game.Frame();
            Assert.NotEmpty(shown(program));
            Assert.Empty(shown(program).Except(card.Kept)); // It was there already
        }

        Assert.DoesNotContain(card.Kept, x => x.Id is AssetId { Type: AssetType.Wall or AssetType.Floor or AssetType.WallOverlay }); // Only what is put together from them is shown
        Travel(program);
        long all = program.Store.BytesOnCard;

        // Half of the card is as much as three quarters of that
        program = new Program(HdMods, true);
        card = new Card(all / 2 * 3);
        program.Game.Exchange.Attach(card);
        Travel(program);
        Assert.True(program.Store.BytesOnCard <= all / 4 * 3, $"{program.Store.BytesOnCard} of {all}");
        Assert.InRange(card.Kept.Sum(x => (long)x.SizeInBytes), 1, all / 4 * 3);
        Assert.True(program.Store.KeepsBoth);
    }

    /// <summary>The graphics card is full, the memory isn't: pictures of former maps only go from the card, so nothing is read a second time</summary>
    [HdFact]
    public void AFullGraphicsCardDoesntEmptyTheMemory()
    {
        var opened = Watch();
        var program = new Program(HdMods, true, memory: 100000);
        Travel(program);
        long all = program.Store.BytesOnCard;
        HeadlessGame.IsReadingAhead = true;
        program = new Program(HdMods, true, memory: 100000);
        program.Game.Exchange.Attach(new Card(all / 2 * 3));
        WaitUntil(program, () => program.Store.StateAhead.StartsWith("all", StringComparison.Ordinal), "all");
        program.Prepare();
        var before = Kept(program).Where(x => x.IsHd).ToList();
        opened.Clear();
        Travel(program);
        WaitUntil(program, () => program.Store.StateAhead.StartsWith("all", StringComparison.Ordinal), "all");
        Assert.True(program.Store.KeepsBoth);
        Assert.InRange(program.Store.BytesOnCard, 1, all / 4 * 3);
        Assert.Empty(opened.Where(x => x.Contains("HD_", StringComparison.Ordinal)));
        Assert.Empty(before.Except(Kept(program)));
        Assert.DoesNotContain(PicturesOf(program), x => (int)x.GetType().GetField("Visit")!.GetValue(x)! < 0 && (bool)x.GetType().GetField("IsOnCard")!.GetValue(x)!);
    }

    /// <summary>The memory is only asked for by the thread of the game, which is the only one that changes what is kept. Found by chance before: "Collection was modified"</summary>
    [HdFact]
    public void OnlyTheGameAsksForTheMemory()
    {
        HeadlessGame.IsReadingAhead = true;
        var others = new System.Collections.Concurrent.ConcurrentQueue<string>();
        int game = Environment.CurrentManagedThreadId;
        PictureStore.MemoryOfProgram = () =>
        {
            if (Environment.CurrentManagedThreadId != game) others.Enqueue(Environment.StackTrace);
            return 500L << 20;
        };
        var program = new Program(HdMods, true, "Map.Jirinaar 45 54", 100000);
        foreach (var map in new[] { "Kenget", "HunterClanCellar", "Jirinaar" }) // They lead to other maps in 3D
        {
            program.Do($"load_map Map.{map}");
            var work = typeof(PictureStore).GetField("_isColouredAhead", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            WaitUntil(program, () => (bool)work.GetValue(program.Store)!, "the colours ahead");
            for (int i = 0; i < 60; i++) { program.Game.Frame(); Thread.Sleep(5); }
        }

        Assert.True(others.IsEmpty, $"{others.Count} times, e.g. {others.FirstOrDefault()}");
        Assert.Empty(program.Game.Game.Observer.Errors);
    }

    static long BytesOf(Program program)
    {
        return PicturesOf(program).Sum(x => (long)x.GetType().GetField("Bytes")!.GetValue(x)!);
    }

    /// <summary>F11 and at once F11 again, and only one set is kept: nobody waits for the other one any more, so its reading ends, nothing of it stays, and the memory is cleaned up as always</summary>
    [HdTheory]
    [InlineData(0)]
    [InlineData(3072)]
    public void WhoeverGivesUpLeavesNothingBehind(int memory)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.Interactive;
        var program = new Program(HdMods, false, "Map.Jirinaar 45 54", memory);
        for (int delay = 0; delay < 5; delay++)
        {
            program.Game.Type(Key.F11);
            Assert.NotEqual(System.Runtime.GCLatencyMode.Interactive, System.Runtime.GCSettings.LatencyMode);
            for (int i = 0; i < delay && program.Switch.IsWaiting; i++) { Thread.Sleep(30 * delay); program.Game.Frame(); }
            if (!program.Switch.IsWaiting) break; // It was quicker
            program.Game.Type(Key.F11);
            program.Wait();
            Assert.False(program.Mods.IsHd);
            if (memory > 0) { program.Prepare(); program.Do("load_map Map.TorontoBegin"); program.Do("load_map Map.Jirinaar"); break; }

            program.Game.Frames(3);
            Assert.Null(typeof(PictureStore).GetField("_reading", all)!.GetValue(program.Store));
            Assert.Equal(System.Runtime.GCLatencyMode.Interactive, System.Runtime.GCSettings.LatencyMode);
            Assert.DoesNotContain(HdIds(program), x => program.Mods.GetPicture(x, true) != null);
        }

        if (memory > 0) program.Prepare();
        Assert.Equal(System.Runtime.GCLatencyMode.Interactive, System.Runtime.GCSettings.LatencyMode);
        if (!program.Mods.IsHd) program.Toggle(); // Otherwise it was quicker
        Assert.True(program.Mods.IsHd);
    }

    static List<AssetId> HdIds(Program program) => new[] { AssetType.Wall, AssetType.Floor, AssetType.CoreGfx, AssetType.Portrait }.SelectMany(AssetMapping.Global.EnumerateAssetsOfType).Where(program.Mods.IsInHd).ToList();

    /// <summary>Not even the pictures of one map fit: only one set is kept, and F11 works as it did, with a moment of reading</summary>
    [HdFact]
    public void WithTooLittleRoomItStillWorks()
    {
        var program = new Program(HdMods, true, "Map.Jirinaar 45 54", 400);
        program.Game.Frames(60);
        for (int i = 0; i < 400 && program.Store.KeepsBoth; i++) { program.Game.Frame(); Thread.Sleep(5); }
        Assert.False(program.Store.KeepsBoth);
        for (int i = 0; i < 4; i++)
        {
            program.Toggle();
            Assert.Equal(i % 2 != 0, program.Mods.IsHd);
        }

        program.Game.Frames(200);
        Settle(program);
        AssertSame(Open("town in 3D", HdMods, true).Look(), program.Look(), "without room");
        Assert.Empty(program.Game.Game.Observer.Errors);
    }

    /// <summary>The colours of walls that take as long as the test wants, or that can't be put together at all</summary>
    sealed class SlowColours : IPalette
    {
        readonly SimpleTexture<uint> _texture = new(null, 256, 1);
        int _asked;
        public SlowColours() => _texture.AddRegion(0, 0, 256, 1);
        public ManualResetEventSlim Gate { get; } = new();
        public bool IsBroken { get; init; }
        public int Asked => _asked;
        public uint Id => 1;
        public string Name => "Slow";
        public bool IsAnimated => false;
        public IEnumerable<(byte, int)> AnimatedEntries => [];
        public IReadOnlyTexture<uint> Texture
        {
            get
            {
                Interlocked.Increment(ref _asked);
                Assert.True(Gate.Wait(60_000));
                return IsBroken ? throw new InvalidOperationException("No colours") : _texture;
            }
        }
    }

    const int SlowWalls = 40;

    /// <summary>Walls of the other set that are being put together from now on</summary>
    static TilemapKey AddSlowWalls(Program program, SlowColours colours)
    {
        var stone = new SimpleTexture<byte>(null, "Stone", 4, 4, new byte[16]);
        stone.AddRegion(0, 0, 4, 4);
        bool wasOpen = colours.Gate.IsSet;
        colours.Gate.Set();
        var walls = new CompositedTexture(AssetId.None, "Walls", colours);
        if (!wasOpen) colours.Gate.Reset();
        for (int i = 1; i <= SlowWalls; i++) walls.AddTexture(i, stone, 0, 0, null, false);
        var key = new TilemapKey(Base.Map.Drinno, !program.Mods.IsHd, false);
        program.Store.AddTilemap(key, new Tilemap { DayWalls = walls }, true);
        Assert.True(SpinWait.SpinUntil(() => colours.Asked > 0, 30_000)); // At work
        return key;
    }

    /// <summary>False if it doesn't come back by itself</summary>
    static bool ComesBack(Action action)
    {
        Exception fault = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { fault = e; } }) { IsBackground = true };
        thread.Start();
        bool result = thread.Join(30_000);
        PictureStore.MemoryOfProgram = () => 0; // Lets it go
        thread.Join(30_000);
        Assert.Null(fault);
        return result;
    }

    static object WallsOf(Program program, TilemapKey key) =>
        ((System.Collections.IDictionary)typeof(PictureStore).GetField("_tilemaps", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(program.Store)!)[key];

    /// <summary>The party leaves the map while walls are being put together, and there isn't room enough. That went on for ever: the oldest map was the one whose walls were left alone</summary>
    [HdTheory]
    [InlineData("another map")]
    [InlineData("another game")]
    [InlineData("the end of the program")]
    public void WallsAreGivenUpWhileTheyArePutTogether(string how)
    {
        var program = new Program(HdMods, true, "Map.Jirinaar 45 54", 900);
        program.Prepare();
        var colours = new SlowColours();
        var key = AddSlowWalls(program, colours);
        PictureStore.MemoryOfProgram = () => 1000L << 20;
        var work = (System.Threading.Tasks.Task)WallsOf(program, key).GetType().GetField("Work")!.GetValue(WallsOf(program, key));
        var store = program.Store;
        Assert.True(ComesBack(() =>
        {
            if (how == "another map") program.Do("load_map Map.TorontoBegin");
            else if (how == "another game") program.Do("new_game Map.TorontoBegin 31 76");
            else program.Switch.Remove();
        }));
        Assert.False(work.IsCompleted); // Nobody waited for it
        Assert.False(store.HasTilemap(key));
        int asked = colours.Asked;
        colours.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => work.IsCompleted, 30_000));
        Assert.True(work.IsCanceled);
        Assert.InRange(colours.Asked, asked, asked + SlowWalls / 2); // And the threads stop soon
        if (how == "the end of the program") return;
        program.Prepare();
        Assert.Equal(1, program.Toggle());
        Assert.Empty(program.Game.Game.Observer.Errors);
    }

    /// <summary>In the way as well: F11 when there is no room for both sets throws the other one away, also what is only being made</summary>
    [HdFact]
    public void NothingOfTheOtherSetStaysBehind()
    {
        var program = new Program(HdMods, true, "Map.Jirinaar 45 54");
        program.Prepare();
        var colours = new SlowColours();
        var key = AddSlowWalls(program, colours);
        program.Store.ForgetOthers();
        Assert.Null(WallsOf(program, key));
        colours.Gate.Set();
    }

    /// <summary>If the threads can't put them together it is told once, and nobody waits for them again and again</summary>
    [HdTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void WallsThatCannotBePreparedHoldNobodyUp(bool isAskedFor)
    {
        var program = new Program(HdMods, true, "Map.Jirinaar 45 54");
        program.Prepare();
        var colours = new SlowColours { IsBroken = true };
        var key = AddSlowWalls(program, colours);
        colours.Gate.Set();
        if (isAskedFor) Assert.Null(program.Store.FindTilemap(key)); // So it is put together there
        program.Game.Frames(60);
        program.Prepare();
        Assert.True(program.Store.HasTilemap(key));
        Assert.Null(program.Store.FindTilemap(key));
        Assert.Single(program.Game.Game.Observer.Errors, x => x.Contains("No colours", StringComparison.Ordinal));
        Assert.Equal(1, program.Toggle());
    }

    /// <summary>Another game has the pictures that are there, as no game changes them, and whatever was being read for the last one doesn't get in its way</summary>
    [HdTheory]
    [InlineData("new_game Map.Jirinaar 45 54")]
    [InlineData("synth_scenario jirinaar")]
    public void AnotherGameBeginsAfresh(string another)
    {
        var opened = Watch(); // Before the program, it only looks at the start who wants to know
        var program = new Program(HdMods, true, "Map.Jirinaar 45 54");
        program.Prepare();
        Assert.Contains(opened, x => x.Contains("HD_3d", StringComparison.Ordinal));
        program.Do("new_game Map.TorontoBegin 31 76");
        opened.Clear();
        program.Do(another); // In the middle of reading
        Assert.DoesNotContain(opened, x => x.Contains("HD_3d", StringComparison.Ordinal));
        program.Prepare();
        program.Toggle();
        Assert.False(program.Mods.IsHd);
        Assert.Empty(program.Game.Game.Observer.Errors);
    }

    [HdFact]
    public void StartedWithoutHdNoFileOfItIsRead()
    {
        var opened = new HashSet<string>();
        HeadlessGame.IsHidden = x => { if (x.Replace('\\', '/').Contains("/mods/HD_", StringComparison.OrdinalIgnoreCase)) lock (opened) opened.Add(Path.GetFileName(x.TrimEnd('/', '\\'))); return false; };
        var program = new Program(HdMods, false, "Map.Jirinaar 45 54", 0); // 0: nothing in advance either
        program.Do("inv:open PartyMember.Tom");
        program.Game.Frames(60);
        Assert.True(program.Mods.HasHd);
        Assert.Equal([], opened.Where(x => !HdMods.Contains(x) && x is not ("modinfo.json" or "assets.json"))); // The latter is only looked for, see ModLoader
        Assert.All(HdMods, x => Assert.False(IsListRead(program, x), x));
        program.Toggle();
        Assert.Contains(opened, x => x.EndsWith(".png", StringComparison.Ordinal));
    }

    static bool IsListRead(Program program, string name)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var mods = (UAlbion.Game.Assets.ModInfo[])program.Mods.GetType().GetField("_hdMods", all)!.GetValue(program.Mods);
        return ((Lazy<AssetConfig>)typeof(UAlbion.Game.Assets.ModInfo).GetField("_assetConfig", all)!.GetValue(mods.Single(x => x.Name == name))).IsValueCreated;
    }

    /// <summary>Found by the tests above: a thread took the colours before another one had finished them, and the picture was painted with the wrong ones</summary>
    [GameDataFact]
    public void ColoursAreCompleteForEveryThread()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var palette = (AlbionPalette)assets.LoadPalette(Base.Palette.Toronto2D);
        for (int i = 0; i < 200; i++)
        {
            typeof(AlbionPalette).GetField("_unambiguous", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(palette, null);
            using var start = new Barrier(4);
            var seen = Enumerable.Range(0, 4).Select(_ => System.Threading.Tasks.Task.Factory.StartNew(() => { start.SignalAndWait(); return palette.GetUnambiguousPalette().ToArray(); }, CancellationToken.None, System.Threading.Tasks.TaskCreationOptions.LongRunning, System.Threading.Tasks.TaskScheduler.Default)).ToList();
            Assert.All(seen, x => Assert.Equal(palette.GetUnambiguousPalette(), x.Result));
        }
    }

    /// <summary>A file is missing, or it is empty, half or something else: that of the original, one line in the log, and the game goes on</summary>
    [HdTheory]
    [InlineData("missing")]
    [InlineData("damaged")]
    public void TheOriginalStandsIn(string fault)
    {
        var expected = Open("town in 3D", HdMods, false).Look(false);
        HeadlessGame.IsHidden = x => fault == "missing" && x.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && x.Contains("HD_", StringComparison.Ordinal);
        if (fault == "damaged") HidingFileSystem.IsDamaged = x => x.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && x.Contains("HD_", StringComparison.Ordinal);
        try
        {
            var program = Open("town in 3D", HdMods, false);
            program.Game.Game.Observer.Errors.Clear();
            program.Toggle();
            Settle(program);
            Assert.True(program.Mods.IsHd);
            AssertSame(expected, program.Look(false), fault);
            if (fault == "damaged")
            {
                Assert.NotEmpty(program.Game.Game.Observer.Errors);
                program.Toggle();
                program.Toggle();
                Settle(program);
                Assert.Equal(program.Game.Game.Observer.Errors.Distinct(), program.Game.Game.Observer.Errors); // Once for each picture
                Assert.All(program.Game.Game.Observer.Errors, x => Assert.Contains("HD picture", x, StringComparison.Ordinal));
            }
        }
        finally { HidingFileSystem.IsDamaged = null; }
    }

    /// <summary>Whoever keeps nothing reads them again with every switch, and is told only once</summary>
    [HdFact]
    public void ADamagedPictureIsToldOnce()
    {
        HidingFileSystem.IsDamaged = x => x.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && x.Contains("HD_", StringComparison.Ordinal);
        try
        {
            var program = new Program(HdMods, false, "Map.Jirinaar 45 54", 0);
            for (int i = 0; i < 4; i++) program.Toggle();
            program.Game.Frames(5);
            var errors = program.Game.Game.Observer.Errors;
            Assert.True(errors.Count > 10, $"{errors.Count}");
            Assert.Equal(errors.Distinct(), errors);
        }
        finally { HidingFileSystem.IsDamaged = null; }
    }

    /// <summary>A file that couldn't be read for a moment, e.g. as a scanner had it: on the next map it is tried again. One that is really damaged is read once for each map, and told once</summary>
    [HdTheory]
    [InlineData(true, 3072)]
    [InlineData(false, 3072)]
    [InlineData(true, 0)]
    public void ALockedPictureIsTriedAgainOnTheNextMap(bool isHd, int memory)
    {
        bool isLocked = false;
        var tried = new Dictionary<string, int>();
        HidingFileSystem.IsDamaged = x =>
        {
            if (!x.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || !x.Contains("HD_3dWalls", StringComparison.Ordinal) && !x.Contains("HD_3dFloors", StringComparison.Ordinal)) return false;
            lock (tried) tried[x] = tried.GetValueOrDefault(x) + 1;
            return isLocked;
        };

        void visit(Program program, string map) // Both sets are there, as when somebody stays for a while
        {
            tried.Clear();
            program.Do($"load_map Map.{map}");
            if (memory > 0) program.Prepare();
            if (!program.Mods.IsHd) program.Toggle();
            program.Game.Frames(5);
        }

        List<string> play(int locked)
        {
            isLocked = false;
            var program = new Program(HdMods, isHd, memory: memory); // Errors from before its first picture are lost
            isLocked = locked > 0;
            program.Do("new_game Map.Jirinaar 45 54");
            for (byte n = 0; n < 96; n++) program.Game.Raise(new NpcOffEvent(n)); // They walk about
            if (memory > 0) program.Prepare();
            if (!isHd) program.Toggle();
            for (int i = 1; i <= 3; i++)
            {
                if (locked == i) isLocked = false;
                visit(program, "TorontoBegin");
                visit(program, "Jirinaar");
                if (locked > 0)
                {
                    Assert.All(tried, x => Assert.True(x.Value == 1, $"{x.Key} {x.Value} times"));
                    Assert.True((i == locked || isLocked) == tried.Count > 0, $"visit {i} of {locked}: {tried.Count} files"); // Those that were damaged, and nothing afterwards
                }
            }

            var errors = program.Game.Game.Observer.Errors;
            Assert.Equal(locked > 0, errors.Count > 0);
            Assert.Equal(errors.Distinct(), errors);
            Settle(program);
            return program.Look();
        }

        try
        {
            if (memory > 0)
            {
                var right = play(0);
                foreach (int locked in new[] { 1, 3 }) AssertSame(right, play(locked), $"readable again after {locked} visits");
                Assert.NotEqual(right, play(9)); // Really damaged
            }
            else // Nothing is kept, so only the picture counts
            {
                isLocked = true;
                var program = new Program(HdMods, isHd, "Map.Jirinaar 45 54", 0);
                isLocked = false;
                visit(program, "TorontoBegin");
                visit(program, "Jirinaar");
                Settle(program);
                var seen = program.Look();
                program = new Program(HdMods, isHd, "Map.Jirinaar 45 54", 0);
                visit(program, "TorontoBegin");
                visit(program, "Jirinaar");
                Settle(program);
                AssertSame(program.Look(), seen, "nothing kept");
            }
        }
        finally { HidingFileSystem.IsDamaged = null; }
    }

    /// <summary>Tiles of the ground are damaged. That is no reason to put the walls of a town together again, all of them are whole</summary>
    [HdFact]
    public void WholeWallsStayWhenSomethingElseIsDamaged()
    {
        HidingFileSystem.IsDamaged = x => x.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && x.Contains("HD_Tiles2D", StringComparison.Ordinal);
        try
        {
            var program = new Program(HdMods, true, "Map.Jirinaar 45 54");
            program.Prepare();
            int made = program.Etm.Made;
            program.Do("load_map Map.TorontoBegin");
            program.Prepare();
            Assert.True(program.Mods.HasDamaged);
            program.Do("load_map Map.Jirinaar");
            program.Prepare();
            Assert.Equal(made, program.Etm.Made);
        }
        finally { HidingFileSystem.IsDamaged = null; }
    }

    /// <summary>Everywhere at once: to another map while the pictures are read, back from the backpack in the same moment</summary>
    [HdTheory]
    [InlineData("teleport Map.Nakiridaani 120 120")]
    [InlineData("teleport Map.HunterClanCellar 14 20")]
    [InlineData("inv:open PartyMember.Tom")]
    [InlineData("encounter MonsterGroup.TwoSkrinn1 CombatBackground.Dungeon")]
    [InlineData("push_scene MainMenu")]
    public void SomethingHappensWhileItIsRead(string what)
    {
        foreach (bool isHd in new[] { true, false })
        {
            var program = new Program(HdMods, isHd, "Map.Jirinaar 45 54");
            program.Game.Type(Key.F11);
            program.Do(what);
            program.Wait();
            Settle(program);
            program.Prepare(); // The next program takes the list of the assets away from its threads
            var started = new Program(HdMods, !isHd, "Map.Jirinaar 45 54");
            started.Do(what);
            Settle(started);
            bool isLand = what.Contains("Nakiridaani", StringComparison.Ordinal); // Its animals go where they like
            AssertSame(started.Look(!isLand).Distinct().ToList(), program.Look(!isLand).Distinct().ToList(), what);
            Assert.Empty(program.Game.Game.Observer.Errors);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- Read ahead

    static void WaitUntil(Program program, Func<bool> isDone, string what)
    {
        for (int i = 0; i < 12000 && !isDone(); i++) { program.Game.Frame(); Thread.Sleep(5); }
        Assert.True(isDone(), $"{what}: {program.Store.StateAhead}");
    }

    static bool IsRead(Program program, IEnumerable<AssetId> ids) => ids.All(x => program.Mods.GetPicture(x, true) != null);
    static List<AssetId> OfMap(Program program, MapId map)
    {
        var ahead = new PicturesAhead(program.Mods, program.Game.Exchange.Resolve<UAlbion.Api.IFileSystem>(), program.Game.Exchange.Resolve<IPathResolver>());
        return ahead.Plan(map).TakeWhile(x => x.Id.Type is not (AssetType.CoreGfx or AssetType.Slab)).Select(x => x.Id).ToList();
    }

    /// <summary>The maps that this one leads to come first. Whoever goes there waits for no file, and the graphics card has nothing of them before</summary>
    [HdFact]
    public void WhereThisMapLeadsIsReadAhead()
    {
        HeadlessGame.IsReadingAhead = true;
        var opened = Watch();
        var program = new Program(["HD_3dWalls", "HD_3dFloors"], true, "Map.JirinaarTownHall 10 10");
        var town = OfMap(program, Base.Map.Jirinaar);
        Assert.True(town.Count > 30, $"{town.Count}");
        WaitUntil(program, () => IsRead(program, town), "the town");
        WaitUntil(program, () => program.Store.StateAhead.StartsWith("all", StringComparison.Ordinal), "the rest");
        program.Prepare();
        Assert.NotEmpty(opened);
        opened.Clear();
        program.Do("teleport Map.Jirinaar 45 54 North 255 0");
        Assert.Empty(opened);
        Assert.Contains(program.Etm.Maps.Single().Pictures, x => x.Texture != null && x.Texture == program.Mods.GetPicture(town[0], true)?.Asset);
        Assert.Empty(program.Game.Game.Observer.Errors);
    }

    /// <summary>Two minutes of play: the cache lets go of whatever nobody has asked for and nobody else holds</summary>
    static void LetTimePass(Program program)
    {
        for (int i = 1; i <= 2; i++)
        {
            var now = DateTime.UtcNow.AddMinutes(i);
            UAlbion.Game.Assets.AssetCache.Now = () => now;
            program.Game.Raise(new CycleCacheEvent());
            for (int j = 0; j < 3; j++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
        }

        program.Game.Raise(new CycleCacheEvent());
    }

    static List<(AssetId Id, bool IsHd)> Kept(Program program) =>
        [.. ((System.Collections.IDictionary)typeof(PictureStore).GetField("_pictures", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(program.Store)!).Keys.Cast<(AssetId, bool)>()];

    /// <summary>Whatever the store keeps can still be found after minutes of play, whoever has read it: ahead, for this map, for the next one, or the game by itself</summary>
    [HdTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatWasReadAheadIsStillThereAfterMinutes(bool isHd)
    {
        HeadlessGame.IsReadingAhead = true;
        var opened = Watch();
        var program = new Program(HdMods, true, "Map.JirinaarTownHall 10 10", 100000);
        var (town, far) = (OfMap(program, Base.Map.Jirinaar), OfMap(program, Base.Map.Kenget));
        var assets = program.Game.Exchange.Resolve<IAssetManager>();
        program.Game.Exchange.Resolve<IPictureStore>().Fetch((UAlbion.Formats.Assets.Maps.BaseMapData)assets.LoadMap(Base.Map.Kenget));
        var shown = town.Where(x => x.Type == AssetType.Wall).Take(3).ToList();
        foreach (var id in shown) Assert.NotNull(assets.LoadTexture(id));
        WaitUntil(program, () => program.Store.StateAhead.StartsWith("all", StringComparison.Ordinal), "all");
        program.Prepare();
        if (!isHd) program.Toggle();
        var kept = Kept(program);
        Assert.True(kept.Count(x => x.IsHd) > 1000, $"{kept.Count}");
        Assert.All(shown, x => Assert.Contains((x, true), kept));
        Assert.All(far, x => Assert.Contains((x, true), kept));

        LetTimePass(program);
        Assert.Empty(kept.Where(x => program.Mods.GetPicture(x.Id, x.IsHd) == null));
        if (!isHd) program.Toggle();
        opened.Clear();
        program.Do("teleport Map.Jirinaar 45 54 North 255 0");
        Assert.Empty(opened);
        program.Prepare();
        LetTimePass(program);
        Assert.Empty(Kept(program).Where(x => program.Mods.GetPicture(x.Id, x.IsHd) == null)); // Those of a map that was shown too
    }

    /// <summary>A file is locked for a moment while it is read ahead, and the party goes to another map before the picture is taken. The one of the original only stands in for it until then</summary>
    [HdFact]
    public void ALockedPictureReadAheadIsTriedAgain()
    {
        HeadlessGame.IsReadingAhead = true;
        bool isLocked = true;
        int hits = 0;
        HidingFileSystem.IsDamaged = x =>
        {
            if (!Volatile.Read(ref isLocked) || !x.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || !x.Contains("HD_3dWalls", StringComparison.Ordinal)) return false;
            Interlocked.Increment(ref hits);
            return true;
        };
        try
        {
            var program = new Program(HdMods, true, "Map.JirinaarTownHall 10 10", 100000);
            program.Prepare();
            int before = Volatile.Read(ref hits); // Those of this map
            System.Threading.Tasks.Task<PicturesAheadBatch> reading() => (System.Threading.Tasks.Task<PicturesAheadBatch>)typeof(PictureStore).GetField("_readingAhead", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(program.Store);
            bool isHalf(AssetId id, object picture) => ((ITexture)program.Mods.LoadOriginal(id)).Width == ((ITexture)picture).Width;
            List<AssetId> damaged = [];
            for (int i = 0; i < 20000 && damaged.Count == 0; i++)
            {
                program.Game.Frame();
                Thread.Sleep(1);
                if (Volatile.Read(ref hits) == before || reading() is not { } work) continue;
                work.Wait();
                damaged = [.. work.Result.Pictures.Where(x => x.AssetId.Type == AssetType.Wall && isHalf(x.AssetId, x.Asset)).Select(x => x.AssetId)];
            }

            Volatile.Write(ref isLocked, false);
            Assert.NotEmpty(damaged); // Nobody has taken them yet
            program.Do("load_map Map.TorontoBegin");
            WaitUntil(program, () => program.Store.StateAhead.StartsWith("all", StringComparison.Ordinal), "all");
            Assert.All(damaged, x => Assert.False(isHalf(x, program.Mods.GetPicture(x, true).Asset), $"{x}"));
        }
        finally { HidingFileSystem.IsDamaged = null; }
    }

    /// <summary>The party goes to another map while the last pictures of a plan are on their way. They, or the failure to read them, say nothing about the plan of the new map</summary>
    [HdTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThePlanOfTheMapBeforeDoesntEndTheNewOne(bool isRead)
    {
        HeadlessGame.IsReadingAhead = true;
        var program = new Program(HdMods, true, "Map.JirinaarTownHall 10 10", 100000);
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var reading = typeof(PictureStore).GetField("_readingAhead", any)!;
        WaitUntil(program, () => reading.GetValue(program.Store) is System.Threading.Tasks.Task, "a batch");
        ((System.Threading.Tasks.Task)reading.GetValue(program.Store)).Wait();
        typeof(PictureStore).GetMethod("BeginPlan", any)!.Invoke(program.Store, null); // As on a new map
        reading.SetValue(program.Store, isRead
            ? System.Threading.Tasks.Task.FromResult(new PicturesAheadBatch([], [], false, true))
            : System.Threading.Tasks.Task.FromException<PicturesAheadBatch>(new IOException("only a test")));
        WaitUntil(program, () => program.Store.StateAhead.StartsWith("all", StringComparison.Ordinal), "all");
        Assert.DoesNotContain(OfMap(program, Base.Map.Jirinaar), x => program.Mods.GetPicture(x, true) == null);
    }

    /// <summary>While there is room, the pictures of this map come before anybody opens another map. Somebody could be waiting for them</summary>
    [HdFact]
    public void NoOtherMapIsReadBeforeThePicturesOfThisOne()
    {
        HeadlessGame.IsReadingAhead = true;
        var program = new Program(HdMods, true, "Map.JirinaarTownHall 10 10", 100000);
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(PictureStore).GetMethod("BeginPlan", any)!.Invoke(program.Store, null);
        typeof(PictureStore).GetField("_readingAhead", any)!.SetValue(program.Store, null);
        for (int i = 0; i < 2000 && typeof(PictureStore).GetField("_readingAhead", any)!.GetValue(program.Store) == null; i++)
        {
            Assert.Null(typeof(PictureStore).GetField("_findingNear", any)!.GetValue(program.Store));
            program.Game.Frame();
            Thread.Sleep(1);
        }

        Assert.NotNull(typeof(PictureStore).GetField("_readingAhead", any)!.GetValue(program.Store));
        WaitUntil(program, () => (bool)typeof(PictureStore).GetField("_isNearKnown", any)!.GetValue(program.Store)!, "the marks");
        Assert.StartsWith("all", program.Store.StateAhead, StringComparison.Ordinal);
    }

    /// <summary>Most of the time of the first map was that .NET runs new loops slowly at first. No test can see that here, it has a program of its own</summary>
    [Fact]
    public void TheProgramDoesntBeginWithSlowLoops()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "UAlbion", "UAlbion.csproj"))) root = root.Parent;
        Assert.NotNull(root);
        Assert.Contains("<TieredCompilationQuickJitForLoops>false</TieredCompilationQuickJitForLoops>", File.ReadAllText(Path.Combine(root.FullName, "src", "UAlbion", "UAlbion.csproj")), StringComparison.Ordinal);
    }

    /// <summary>The memory of the whole PC is full, whoever has it: nothing more is read ahead, and what is there stays. On the next map it is tried again</summary>
    [HdFact]
    public void AFullPcStopsReadingAheadUntilTheNextMap()
    {
        HeadlessGame.IsReadingAhead = true;
        bool isFull = false;
        PictureStore.IsPcFull = () => isFull;
        var program = new Program(HdMods, true, "Map.JirinaarTownHall 10 10", 100000);
        WaitUntil(program, () => program.Store.StateAhead.StartsWith("reading", StringComparison.Ordinal), "reading");
        isFull = true;
        WaitUntil(program, () => program.Store.StateAhead.StartsWith("no room", StringComparison.Ordinal), "no room");
        var before = Kept(program);
        Assert.InRange(before.Count(x => x.IsHd), 1, 1000);
        isFull = false;
        for (int i = 0; i < 300; i++) { program.Game.Frame(); Thread.Sleep(5); }
        Assert.StartsWith("no room", program.Store.StateAhead, StringComparison.Ordinal); // Nobody asks all the time
        Assert.Empty(before.Where(x => program.Mods.GetPicture(x.Id, x.IsHd) == null));

        program.Do("load_map Map.TorontoBegin");
        WaitUntil(program, () => program.Store.StateAhead.StartsWith("all", StringComparison.Ordinal), "all");
        Assert.Empty(program.Game.Game.Observer.Errors);
    }

    /// <summary>There is little memory: on every map of a journey the neighbours are there, or nothing is left that counts less. Also if the plan of the map before is still being worked at</summary>
    [HdTheory]
    [InlineData(1600, false)]
    [InlineData(2048, false)]
    [InlineData(2048, true)]
    public void WithLittleMemoryTheNeighboursComeFirst(int limit, bool isHasty)
    {
        HeadlessGame.IsReadingAhead = true;
        PictureStore.MemoryOfProgram = () => 0;
        var program = new Program(HdMods, true, "Map.JirinaarTownHall 10 10", limit);
        PictureStore.MemoryOfProgram = () => (500L << 20) + BytesOf(program);
        bool isOver() => program.Store.StateAhead.StartsWith("no room", StringComparison.Ordinal) || program.Store.StateAhead.StartsWith("all", StringComparison.Ordinal);
        WaitUntil(program, isOver, "the limit");
        var field = typeof(PictureStore).GetField("_readingAhead", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        int whole = 0;
        foreach (var name in new[] { "Kenget", "JirinaarTownHall", "TorontoBegin", "Jirinaar", "HunterClanCellar", "Nakiridaani", "Kenget" })
        {
            if (isHasty) // Something far is being read at this moment
            {
                program.Do("load_map Map.TorontoBegin");
                PictureStore.MemoryOfProgram = () => 0;
                WaitUntil(program, () => field.GetValue(program.Store) is System.Threading.Tasks.Task<PicturesAheadBatch> { IsCompletedSuccessfully: true, Result: { IsNear: false, Pictures.Count: > 0, IsLast: false } } || isOver(), "something far");
                PictureStore.MemoryOfProgram = () => (500L << 20) + BytesOf(program);
            }

            program.Do($"load_map Map.{name}");
            program.Prepare();
            WaitUntil(program, isOver, $"the limit on {name}");
            var ahead = new PicturesAhead(program.Mods, program.Game.Exchange.Resolve<UAlbion.Api.IFileSystem>(), program.Game.Exchange.Resolve<IPathResolver>());
            var near = ahead.FindNear(program.Game.Exchange.Resolve<IMapManager>().Current.MapId, CancellationToken.None).Result;
            int missing = near.Count(x => program.Mods.GetPicture(x, true) == null);
            int far = PicturesOf(program).Count(x => (int)x.GetType().GetField("Visit")!.GetValue(x)! < 0 && !near.Contains(((AssetLoadResult)x.GetType().GetField("Picture")!.GetValue(x)!).AssetId));
            Assert.True(missing == 0 || far == 0, $"{name}: {missing} of {near.Count} neighbours are missing, {far} far ones are there, {BytesOf(program) >> 20} MB {program.Store.StateAhead} {string.Join(" ", near.Where(x => program.Mods.GetPicture(x, true) == null).Take(30))}");
            var wrong = PicturesOf(program).Where(x => (int)x.GetType().GetField("Visit")!.GetValue(x)! < 0).Select(x => (Id: ((AssetLoadResult)x.GetType().GetField("Picture")!.GetValue(x)!).AssetId, IsNear: (bool)x.GetType().GetField("IsNear")!.GetValue(x)!)).Where(x => x.IsNear != near.Contains(x.Id)).ToList();
            Assert.True(wrong.Count == 0, $"{name}: {wrong.Count} pictures have the wrong mark, the next one that needs room would throw away the wrong ones: {string.Join(" ", wrong.Take(10))}");
            if (missing == 0) whole++;
            Assert.InRange(BytesOf(program) >> 20, 0, limit);
        }

        Assert.True(whole > 0); // Otherwise it says nothing about the neighbours
        Assert.Empty(program.Game.Game.Observer.Errors);
    }

    /// <summary>A film runs or the menu is there, nobody has begun a game: it goes on all the same</summary>
    [HdFact]
    public void ReadingAheadNeedsNoGameAndAFilmDoesNotStopIt()
    {
        HeadlessGame.IsReadingAhead = true;
        PictureStore.MemoryOfProgram = () => 9000L << 20;
        var program = new Program(HdMods, true);
        Assert.Equal(0, CountAhead(program));
        PictureStore.MemoryOfProgram = () => 500L << 20;
        program.Do("load_map Map.Jirinaar"); // It asks again on every map
        for (int i = 0; i < 600 && !program.Store.State.StartsWith("reading", StringComparison.Ordinal); i++) program.Game.Frame();
        Assert.StartsWith("reading", program.Store.State); // What this map needs is on its way, and nobody takes it while the film runs. Everything else waited for that
        _ = program.Game.Exchange.RaiseA(new PlayFilmEvent(Base.Video.Intro), null);
        int before = CountAhead(program);
        for (int i = 0; i < 3000 && CountAhead(program) < before + 50; i++) { program.Game.Frame(); Thread.Sleep(5); Assert.True(program.Game.Exchange.Resolve<IVideoManager>().IsFilmRunning); }
        Assert.True(CountAhead(program) >= before + 50, program.Store.StateAhead);
    }

    /// <summary>While the player waits for a map nobody reads anything else</summary>
    [HdFact]
    public void WhoeverWaitsComesFirst()
    {
        var program = new Program(HdMods, true);
        var ids = AssetMapping.Global.EnumerateAssetsOfType(AssetType.ItemGfx).Concat(AssetMapping.Global.EnumerateAssetsOfType(AssetType.Slab)).Where(program.Mods.IsInHd).Take(2).ToList();
        Assert.NotEmpty(ids);
        program.Game.Exchange.Raise(new UnloadMapEvent(), null);
        var quiet = program.Mods.ReadPictures(true, ids, true, CancellationToken.None);
        Assert.Equal(ids.Count, program.Mods.ReadPictures(true, ids, false, CancellationToken.None).Result.Count);
        Assert.False(quiet.Wait(300));
        program.Game.Exchange.Raise(new EngineUpdateEvent(0.01f), null);
        Assert.True(quiet.Wait(30000));
        Assert.Equal(ids.Count, quiet.Result.Count);
    }

    static int CountAhead(Program program) => PicturesOf(program).Count(x => (int)x.GetType().GetField("Visit")!.GetValue(x)! < 0);

    /// <summary>With little memory nothing is read ahead, and with a little more what is near counts more than what is far. The game goes on in any case</summary>
    [HdFact]
    public void ReadingAheadKeepsToTheLimit()
    {
        HeadlessGame.IsReadingAhead = true;
        PictureStore.MemoryOfProgram = () => 0;
        var program = new Program(HdMods, true, "Map.JirinaarTownHall 10 10", 1200);
        PictureStore.MemoryOfProgram = () => (500L << 20) + BytesOf(program);
        WaitUntil(program, () => program.Store.StateAhead.StartsWith("no room", StringComparison.Ordinal), "the limit");
        Assert.True(CountAhead(program) > 20);
        Assert.InRange(BytesOf(program) >> 20, 50, 700);

        // Far away. What it leads to is read now, and others have gone for it
        program.Do("teleport Map.Kenget 20 20 North 255 0");
        var near = OfMap(program, program.Game.Exchange.Resolve<IMapManager>().Current.MapId);
        program.Prepare();
        WaitUntil(program, () => program.Store.StateAhead.StartsWith("no room", StringComparison.Ordinal), "the limit after the journey");
        Assert.True(IsRead(program, near));
        Assert.InRange(BytesOf(program) >> 20, 50, 700);
        Assert.Empty(program.Game.Game.Observer.Errors);
    }

    /// <summary>What a map shows is fetched by several threads if nobody has it yet. It is the same as if it had been read one after the other</summary>
    [HdFact]
    public void AMapThatIsNotThereYetIsFetched()
    {
        var program = new Program(HdMods, true, memory: 0);
        var town = OfMap(program, Base.Map.Jirinaar);
        Assert.False(IsRead(program, town));
        program.Game.Exchange.Resolve<IPictureStore>().Fetch((UAlbion.Formats.Assets.Maps.BaseMapData)program.Game.Exchange.Resolve<IAssetManager>().LoadMap(Base.Map.Jirinaar));
        var needed = town.Where(x => x.Type is AssetType.Wall or AssetType.WallOverlay or AssetType.Floor or AssetType.Object3D).ToList();
        Assert.True(needed.Count > 20);
        Assert.True(IsRead(program, needed));
    }

    /// <summary>The party is already on the next map while the colours of the last one are still being prepared. If that goes wrong then, it is told all the same, once</summary>
    [HdTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatGoesWrongWithTheColoursOfTheLastMapIsTold(bool isNextMap)
    {
        var program = new Program(HdMods, true, memory: 0);
        var field = typeof(PictureStore).GetField("_colouring", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var assets = program.Game.Exchange.Resolve<IAssetManager>();
        var read = OfMap(program, Base.Map.DeviceMaker3D3).Select(x => assets.LoadTexture(x)).ToList(); // Without the colours of that map, and some were painted with other palettes
        var last = new System.Threading.Tasks.TaskCompletionSource();
        field.SetValue(program.Store, last.Task);
        if (isNextMap)
            program.Game.Exchange.Resolve<IPictureStore>().Fetch((UAlbion.Formats.Assets.Maps.BaseMapData)assets.LoadMap(Base.Map.DeviceMaker3D3));
        else
            typeof(PictureStore).GetMethod("StopReading", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(program.Store, null);
        Assert.NotSame(last.Task, field.GetValue(program.Store));
        Assert.Empty(program.Game.Game.Observer.Errors);
        last.SetException(new InvalidOperationException("No colours"));
        for (int i = 0; i < 400 && program.Game.Game.Observer.Errors.Count == 0; i++) Thread.Sleep(5);
        Assert.Contains("No colours", Assert.Single(program.Game.Game.Observer.Errors), StringComparison.Ordinal);
        GC.KeepAlive(read);
    }

    /// <summary>And the map asks for that. Otherwise the thread of the game would read them alone, one after the other</summary>
    [HdFact]
    public void AMapFetchesItsPictures()
    {
        var threads = new HashSet<int>();
        HeadlessGame.IsHidden = x =>
        {
            if (x.Contains("HD_3dWalls", StringComparison.Ordinal) && x.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) lock (threads) threads.Add(Environment.CurrentManagedThreadId);
            return false;
        };
        var program = new Program(HdMods, true, memory: 0); // So nobody reads anything beside the game
        threads.Clear();
        program.Do("load_map Map.Jirinaar");
        Assert.True(threads.Count > 1, $"{threads.Count}");
    }

    /// <summary>For the fields of the original it looks for hundreds of sheets and maps of dungeons that don't exist. Once is enough</summary>
    [GameDataFact]
    public void TheAutosaveLooksOnlyOnce()
    {
        int files = 0;
        HeadlessGame.IsHidden = _ => { Interlocked.Increment(ref files); return false; };
        var program = new Program([], false);
        int save() { int before = Volatile.Read(ref files); program.Do($"save_game {PartyRulesTests.SaveSlot} test"); return Volatile.Read(ref files) - before; }
        try
        {
            save();
            int again = save();
            Assert.InRange(again, 0, 100);
        }
        finally
        {
            var path = program.Game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{PartyRulesTests.SaveSlot}");
            foreach (var x in new[] { "", ".words", ".png", ".time" }) File.Delete(path + x);
        }
    }

    [Fact]
    public void TheNearestMapsComeFirst()
    {
        MapId map(int x) => new(AssetType.Map, x);
        var next = new Dictionary<MapId, MapId[]> { [map(1)] = [map(2), map(3), MapId.None], [map(2)] = [map(1), map(4)], [map(3)] = [map(4), map(5)], [map(4)] = [], [map(5)] = [map(1)] };
        Assert.Equal([(map(1), 0), (map(2), 1), (map(3), 1), (map(4), 2), (map(5), 2)], PicturesAhead.ByDistance(map(1), x => next[x]));
    }

    [Theory]
    [InlineData(2, 1024)]
    [InlineData(8, 2048)]
    [InlineData(16, 4096)]
    [InlineData(64, 6144)]
    public void SmallerComputersKeepLess(long gigabytes, int expected) => Assert.Equal(expected, PictureStore.AutomaticLimit(gigabytes << 30));
}
