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

    static IText Text(string text) => new LiteralText(text);
    static readonly Dictionary<string, Action<MouseGame>> Windows = new()
    {
        ["text"] = x => x.Raise(new ShowMessageEvent(Text("A few words"))),
        ["text of the map"] = x => _ = x.Exchange.RaiseA(new TextEvent(1, TextLocation.PortraitLeft3, SheetId.None), null),
        ["question"] = x => _ = x.Exchange.RaiseQueryA(new YesNoPromptEvent(new StringId(Base.SystemText.InvMsg_ReallyThrowThisItemAway)), null),
        ["number"] = x => _ = x.Exchange.RaiseQueryA(new NumericPromptEvent((TextId)Base.SystemText.MsgBox_EnterNumber, 0, 9999), null),
        ["quantity"] = x => _ = x.Exchange.RaiseQueryA(new ItemQuantityPromptEvent(new StringId(Base.SystemText.InvMsg_TakeHowManyItems), (SpriteId)Base.ItemGfx.ItemSprites, 3, 11, false), null),
        ["person"] = x => _ = x.Exchange.RaiseQueryA(new PartyMemberPromptEvent(new StringId(Base.SystemText.InvMsg_ThisIsAVitalItem)), null),
        ["word"] = x => _ = x.Exchange.RaiseQueryA(new TextPromptEvent(), null),
        ["thing"] = x => _ = x.Exchange.RaiseQueryA(ItemPromptEvent.ForThingsOf(x.Game.Party.Leader.Effective.Inventory, new StringId(Base.SystemText.InvMsg_TakeHowManyItems)), null),
        ["list"] = x => _ = x.Exchange.RaiseQueryA(new ListPromptEvent(Base.SystemText.MsgBox_EnterNumber, Enumerable.Range(0, 5).Select(y => new ListPromptOption(Text($"Line {y}"))).ToList()), null),
        ["talk"] = x =>
        {
            var tom = (UAlbion.Formats.Assets.Sheets.CharacterSheet)x.Game.State.GetSheet(Base.PartySheet.Tom);
            tom.Languages |= x.Game.State.GetSheet(Base.NpcSheet.Riko).Languages;
            _ = x.Exchange.RaiseA(new StartDialogueEvent((AssetId)(SheetId)Base.NpcSheet.Riko), null);
        },
        ["menu of a place"] = x => x.Raise(new ContextMenuEvent(new Vector2(200, 100), Text("Somewhere"), [new ContextMenuOption(Text("Look"), new StopClockEvent(), ContextMenuGroup.Actions)])),
        ["backpack"] = x => x.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)),
    };

    public static TheoryData<string, bool> OpenWindows
    {
        get
        {
            var all = new TheoryData<string, bool>();
            foreach (var window in Windows.Keys)
            {
                all.Add(window, false);
                all.Add(window, true);
            }

            return all;
        }
    }

    /// <summary>Whatever is open over the view in 3D: the pointer is the normal one, the arrows for walking come back afterwards, and a click doesn't walk, turn or look behind it</summary>
    [GameDataTheory]
    [MemberData(nameof(OpenWindows))]
    public void OverAWindowItIsTheNormalOne(string window, bool isLooking)
    {
        var game = new MouseGame(Dungeon);
        if (isLooking)
        {
            game.Raise(new ToggleMouseLookEvent());
            game.Frame();
        }

        var walking = new List<SpriteId>();
        foreach (var place in MouseGame.Places)
        {
            game.Point(place);
            walking.Add(game.Cursor.CursorId);
        }

        Assert.Equal(isLooking ? 1 : 7, walking.Distinct().Count());
        game.Point((180, 20));
        void open()
        {
            Windows[window](game);
            game.Game.Run(0.2f);
            game.Frame();
            game.Deeds.Clear();
        }

        open();
        foreach (var place in MouseGame.Places)
        {
            game.Point(place);
            Assert.True(game.Cursor.CursorId == Base.CoreGfx.Cursor, $"{place}: {game.Cursor.CursorId}");
            if (window is not ("menu of a place" or "backpack")) // Those have a mode of their own, and the menu closes
            {
                game.Press();
                game.Frames(3);
                game.Release();
                Assert.True(game.Deeds.Count == 0, $"{place}: {string.Join(", ", game.Deeds.Take(3))}");
                game.Frame();
                if (game.Cursor.CursorId != Base.CoreGfx.Cursor || place.Y >= 192) // The click has closed it
                    open();
            }
        }

        if (window is "talk" or "menu of a place" or "backpack")
            return;
        foreach (var left in game.Game.Windows.ToList())
            ((Component)left).Remove();
        foreach (var left in ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<UAlbion.Game.Gui.Text.IConversationManager>()).OfType<TextDialog>().ToList())
            left.Remove();
        game.Frames(2);
        var after = new List<SpriteId>();
        foreach (var place in MouseGame.Places)
        {
            game.Point(place);
            after.Add(game.Cursor.CursorId);
        }

        Assert.Equal(walking, after);
    }

    static (NumericPromptDialog Window, AlbionTask<int> Answer) AskForTheCode(MouseGame game)
    {
        var answer = game.Exchange.RaiseQueryA(new NumericPromptEvent((TextId)Base.SystemText.MsgBox_EnterNumber, 0, 9999), null);
        game.Frame();
        return (game.Game.Windows.OfType<NumericPromptDialog>().Single(), answer);
    }

    static Rectangle PlaceOf(MouseGame game, Func<IUiElement, bool> isIt) => game.Exchange.Resolve<ILayoutManager>().GetLayout().DepthFirstSearch(x => isIt(x.Element)).Last().Extents;

    /// <summary>The window for numbers: its buttons and its slider with the mouse, in 2D and in 3D. In 3D the handle of the slider could not be moved at all</summary>
    [GameDataTheory]
    [InlineData("Map.TorontoBegin 31 76")]
    [InlineData(Dungeon)]
    public void ANumberWithTheMouse(string map)
    {
        var game = new MouseGame(map);
        var (window, answer) = AskForTheCode(game);
        var ok = ConversationPlayer.Descendants(window).OfType<Button>().Last();
        var slider = PlaceOf(game, x => x is Slider);
        game.Point((slider.Right - 6, slider.Y + 7)); // ">"
        game.Click();
        game.Click();
        Assert.Equal(2, window.Value);

        game.Point((slider.X + 25, slider.Y + 7)); // The handle
        game.Press();
        game.Frame();
        game.Point((slider.X + 50, slider.Y + 7));
        Assert.InRange(window.Value, 3000, 7000);
        game.Point((slider.X + 300, slider.Y + 7));
        Assert.Equal(9999, window.Value);
        game.Release();
        var place = PlaceOf(game, x => x == ok);
        game.Point((place.X + 5, place.Y + 5));
        game.Click();
        Assert.Equal(9999, answer.GetResult());
    }

    /// <summary>Digit by digit with the keys, as one writes a number</summary>
    [GameDataTheory]
    [InlineData("1042", 0, 9999, 0, 1042)]
    [InlineData("k1 k0 k4 k2", 0, 9999, 0, 1042)]
    [InlineData("7", 1, 11, 1, 7)]
    [InlineData("25", 1, 11, 1, 11)] // No more than there are
    [InlineData("0", 1, 11, 5, 1)]
    [InlineData("12", 10, 20, 15, 12)] // The 1 alone would be too small
    [InlineData("104b2", 0, 9999, 0, 102)]
    [InlineData("b", 0, 9999, 1816, 181)]
    [InlineData("", 0, 9999, 1816, 1816)]
    public void ANumberWithTheKeys(string typed, int min, int max, int start, int expected)
    {
        var game = new MouseGame(Dungeon);
        var answer = game.Exchange.RaiseQueryA(new NumericPromptEvent((TextId)Base.SystemText.MsgBox_EnterNumber, min, max) { Start = start }, null);
        game.Frame();
        bool isPad = typed.StartsWith('k');
        foreach (char c in typed.Replace("k", "").Replace(" ", ""))
            game.Type(c == 'b' ? Key.Backspace : isPad ? (c == '0' ? Key.Keypad0 : Key.Keypad1 + (c - '1')) : c == '0' ? Key.Num0 : Key.Num1 + (c - '1'));
        Assert.False(answer.IsCompleted);
        game.Type(isPad ? Key.KeypadEnter : Key.Return);
        Assert.Equal(expected, answer.GetResult());
        Assert.Empty(game.Game.Windows);
        Assert.Empty(game.Deeds);
    }

    /// <summary>Enter means nothing where one has to choose</summary>
    [GameDataFact]
    public void EnterDoesNotAnswerAQuestion()
    {
        var game = new MouseGame(Dungeon);
        var answer = game.Exchange.RaiseQueryA(new YesNoPromptEvent(new StringId(Base.SystemText.InvMsg_ReallyThrowThisItemAway)), null);
        game.Frame();
        game.Type(Key.Return);
        game.Type(Key.Num0);
        game.Type(Key.Backspace);
        Assert.False(answer.IsCompleted);
        game.Type(Key.Num1);
        Assert.True(answer.GetResult());
    }
}
