using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Input;
using UAlbion.Game.Tests;
using UAlbion.Game.Text;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// What clicks is where the picture of the pointer points. One had to aim beside a button to hit it: with HD pictures all pointers were clicking with the upper left
/// corner of their picture, and in 3D there was the arrow for walking over a window, where that is 31 pixels to the left of its tip
/// </summary>
[Collection(GameDataCollection.Name)]
public sealed class PointerTests : IDisposable
{
    const string Dungeon = "Map.Drinno 32 8", Mod = "_CorrectionTest"; // Nothing with such a name gets into the repository
    static string Folder => Path.Combine(GameDataFactAttribute.BasePath, "mods", Mod);

    public void Dispose()
    {
        HeadlessGame.Mods = ["Albion"];
        if (GameDataFactAttribute.BasePath != null && Directory.Exists(Folder))
            Directory.Delete(Folder, true);
    }

    // Other pictures for the pointers, and not a word about where they point
    static void BuildMod()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "modinfo.json"), """{ "Name": "Pointers", "Description": "", "Author": "", "Version": "0.1.0", "Dependencies": [ "Albion" ], "InheritTypeConfigFrom": "Base", "AssetConfig": "assets.json" }""");
        File.WriteAllText(Path.Combine(Folder, "assets.json"), """{ "coregfx.0-*": { "Files": { "Assets/CoreGraphics": {} }, "Loader": "png8", "Container": "dir", "Pattern": "{id}_{frame}_{name}.png", "Palette": "pal.0" } }""");
        HeadlessGame.Mods = ["Albion", Mod];
    }

    /// <summary>All pointers, in windows of several sizes, set there or before the window got that size, with the pictures of the original and with those of a mod</summary>
    [GameDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItClicksWhereThePicturePoints(bool hasMod)
    {
        if (hasMod)
            BuildMod();
        var game = new MouseGame(Dungeon, 720, 480);
        var assets = game.Exchange.Resolve<IAssetManager>();
        var wrong = new List<string>();
        for (int id = 0; id <= (int)Base.CoreGfx.CursorUpRight; id++)
        {
            var pointer = (SpriteId)(Base.CoreGfx)id;
            var picture = (IReadOnlyTexture<byte>)assets.LoadTexture(pointer);
            foreach (var (width, height) in ((int, int)[])[(720, 480), (1920, 1009), (1920, 1080), (1440, 960), (1366, 768), (2560, 1440), (3840, 2160), (900, 700)])
                foreach (bool isNew in (bool[])[false, true])
                {
                    game.Resize(width, height);
                    if (isNew || (width, height) == (720, 480))
                        game.Raise(new SetCursorEvent(pointer));
                    game.Raise(new SetCursorPositionEvent(300, 200));
                    game.Raise(new PrepareFrameEvent());
                    var drawn = game.Exchange.AllSubscribers
                        .Concat(ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<IBatchManager<SpriteKey, SpriteInfo>>()))
                        .OfType<MockSpriteBatch<SpriteInfo>>().Distinct().Single(x => x.Key.Texture == picture && x.Key.RenderOrder == DrawLayer.Cursor).Instances[0];

                    // Which point of the picture is under the place that clicks?
                    var place = game.Window.PixelToUi(new Vector2(300, 200)) - game.Window.NormToUi(new Vector2(drawn.Position.X, drawn.Position.Y));
                    var (x, y) = ((int)MathF.Round(place.X), (int)MathF.Round(place.Y));
                    bool isAtTheCorner = Math.Max(x, y) < 1; // None of them points there
                    if (isAtTheCorner || (place - Expected[id]).Length() > 0.05f)
                        wrong.Add($"{(Base.CoreGfx)id} {width}x{height}: {place} instead of {Expected[id]}");
                }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count}: {string.Join("\n", wrong.Take(8))}");
    }

    // As in mods/Albion/Meta/MainExe.json, and looked at in the pictures: the tips of the arrows, the middle of the crosses
    static readonly Vector2[] Expected = new (int X, int Y)[]
    {
        (1, 1), (7, 3), (7, 10), (2, 6), (13, 6), (1, 7), (14, 7), (5, 13), (10, 13), (7, 7), (7, 7), (7, 7), (7, 7), (7, 7), (7, 7), (7, 7), (7, 7),
        (1, 1), (12, 7), (8, 9), (8, 12), (1, 1), (9, 9), (10, 10), (14, 10), (3, 3), (13, 3)
    }.Select(x => new Vector2(x.X, x.Y)).ToArray();
}
