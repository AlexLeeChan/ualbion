using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Events.Inventory;
using UAlbion.Formats;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Scenes;
using UAlbion.Game.Text;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Whatever the mouse scrolls can be scrolled with the keys as well, e.g. the map of a dungeon</summary>
[Collection(GameDataCollection.Name)]
public class ScrollKeyTests
{
    const string Dungeon = "Map.TorontoPart3 60 20"; // Larger than the window in both directions

    static T Get<T>(object from, string field) => (T)from.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(from);
    static AutomapScreen Map(MouseGame game) => ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<UAlbion.Game.State.ISceneManager>().ActiveScene).OfType<AutomapScreen>().Single();
    static Vector2 Scrolled(MouseGame game) => Get<Vector2>(Map(game), "_scroll");

    static MouseGame WithMap()
    {
        var game = new MouseGame(Dungeon);
        if (!ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<UAlbion.Game.State.ISceneManager>().GetScene(SceneId.Automap)).OfType<AutomapScreen>().Any())
            game.Exchange.Resolve<UAlbion.Game.State.ISceneManager>().GetScene(SceneId.Automap).Add(new AutomapScreen());
        game.Point((180, 100));
        game.Type(Key.M);
        game.Frames(3);
        Assert.Equal(SceneId.Automap, game.Game.Scene);
        return game;
    }

    public static TheoryData<Key, int, int> Ways => new()
    {
        { Key.Left, -1, 0 }, { Key.Right, 1, 0 }, { Key.Up, 0, -1 }, { Key.Down, 0, 1 }, { Key.A, -1, 0 }, { Key.D, 1, 0 }, { Key.W, 0, -1 }, { Key.S, 0, 1 },
        { Key.Keypad4, -1, 0 }, { Key.Keypad6, 1, 0 }, { Key.Keypad8, 0, -1 }, { Key.Keypad2, 0, 1 }, { Key.Keypad7, -1, -1 }, { Key.Keypad9, 1, -1 }, { Key.Keypad1, -1, 1 }, { Key.Keypad3, 1, 1 }
    };

    [GameDataTheory]
    [MemberData(nameof(Ways))]
    public void TheMapScrollsAsLongAsAKeyIsHeld(Key key, int x, int y)
    {
        var game = WithMap();
        typeof(AutomapScreen).GetField("_scroll", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Map(game), new Vector2(200, 100)); // Room on all sides
        game.Frame();
        var before = Scrolled(game);
        game.Hold(key, 5);
        var first = Scrolled(game) - before;
        Assert.Equal((x, y), (Math.Sign(first.X), Math.Sign(first.Y)));
        Assert.InRange(MathF.Max(MathF.Abs(first.X), MathF.Abs(first.Y)), 60, 100); // 480 in a second, the mouse goes from 0 to 960
        game.Frames(5);
        Assert.Equal(before + first, Scrolled(game)); // Not one step more

        typeof(AutomapScreen).GetField("_scroll", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Map(game), before);
        game.Hold(key, 2, ModifierKeys.LeftShift);
        var second = Scrolled(game) - before;
        Assert.InRange(second.Length() / first.Length(), 0.75f, 0.85f); // Two pictures instead of five, twice as fast
    }

    [GameDataFact]
    public void ItStopsAtTheEdgesAndComesBackToTheParty()
    {
        var game = WithMap();
        var home = Scrolled(game);
        game.Hold(Key.Right, 200);
        var end = Scrolled(game);
        game.Hold(Key.Right, 20);
        Assert.Equal(end, Scrolled(game));
        game.Hold(Key.Left, 2); // At once, and not only after what was too much
        Assert.True(Scrolled(game).X < end.X);
        game.Hold(Key.Up, 200);
        Assert.Equal(0, Scrolled(game).Y);
        game.Type(Key.Home);
        Assert.Equal(home, Scrolled(game));
        game.Hold(Key.Down, 5);
        game.Type(Key.Keypad5);
        Assert.Equal(home, Scrolled(game));
        Assert.Empty(game.Deeds); // The party stands still
        game.Type(Key.Escape);
        game.Frames(3);
        Assert.Equal(SceneId.World3D, game.Game.Scene);
    }

    /// <summary>The mouse was left at the left edge: it doesn't pull against the keys, nor back afterwards. When it is moved it scrolls as before</summary>
    [GameDataFact]
    public void TheMouseAtTheEdgeDoesNotPull()
    {
        var game = WithMap();
        game.Raise(new ShowPartyOnMapEvent());
        game.Hold(Key.Right, 10);
        var start = Scrolled(game);
        game.Point((-30, 100));
        game.Frames(3);
        Assert.True(Scrolled(game).X < start.X);
        start = Scrolled(game);
        game.Hold(Key.Right, 5);
        var after = Scrolled(game);
        Assert.InRange(after.X - start.X, 60, 100);
        game.Frames(10);
        Assert.Equal(after, Scrolled(game));
        game.Type(Key.Home);
        var home = Scrolled(game);
        game.Frames(10);
        Assert.Equal(home, Scrolled(game));
        game.Point((-31, 100));
        game.Frames(3);
        Assert.True(Scrolled(game).X < home.X);
    }

    /// <summary>In 3D Page up and down are for looking up and down, and Escape opens the main menu, but not as long as there is a text</summary>
    [GameDataTheory]
    [InlineData("Map.TorontoBegin 31 76")]
    [InlineData(Dungeon)]
    public void ALongText(string map)
    {
        var game = new MouseGame(map);
        void show() => game.Raise(new ShowMessageEvent(new LiteralText(string.Join(" ", Enumerable.Range(1, 400).Select(x => $"word{x}")))));
        show();
        game.Frames(3);
        var text = ConversationPlayer.Descendants(game.Game.Windows.OfType<TextDialog>().Single()).OfType<UiText>().Single(x => x.MaxScrollOffset > 0);
        game.Type(Key.PageDown);
        Assert.Equal(text.PageSize, text.ScrollOffset);
        game.Type(Key.Down);
        Assert.Equal(text.PageSize + 9, text.ScrollOffset);
        game.Type(Key.Up);
        game.Type(Key.PageUp);
        Assert.Equal(0, text.ScrollOffset);
        game.Type(Key.End);
        Assert.Equal(text.MaxScrollOffset, text.ScrollOffset);
        game.Type(Key.Home);
        Assert.Equal(0, text.ScrollOffset);
        Assert.Single(game.Game.Windows.OfType<TextDialog>());
        game.Type(Key.End);
        game.Type(Key.Return);
        Assert.Empty(game.Game.Windows.OfType<TextDialog>());

        var scene = game.Game.Scene;
        show();
        game.Frames(3);
        for (int i = 0; i < 20 && game.Game.Windows.OfType<TextDialog>().Any(); i++)
            game.Type(Key.Escape);
        Assert.Empty(game.Game.Windows.OfType<TextDialog>());
        Assert.Equal(scene, game.Game.Scene);
        Assert.Empty(game.Deeds);
        Assert.Equal(map == Dungeon ? InputMode.World3D : InputMode.World2D, game.Input.InputMode); // The keys belong to the map again
    }

    [GameDataFact]
    public void LongLists()
    {
        var game = new MouseGame(Dungeon);
        _ = game.Exchange.RaiseQueryA(new ListPromptEvent(Base.SystemText.MsgBox_EnterNumber, Enumerable.Range(0, 30).Select(x => new ListPromptOption(new LiteralText($"Line {x}"))).ToList()), null);
        game.Frame();
        var list = game.Game.Windows.OfType<ListPromptDialog>().Single();
        Check(game, list, "_first", 10, 20);
        list.Remove();

        // Everything a fight can leave behind
        var things = Enumerable.Range(0, Inventory.LootSlotCount).Select(_ => new ItemSlot(default).Set(Base.Item.Torch, 1)).ToArray();
        _ = game.Exchange.RaiseA(new ShowBattleLootEvent(things, 0, 0), null);
        game.Frames(5);
        var loot = ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<UAlbion.Game.State.ISceneManager>().ActiveScene).Concat(game.Exchange.AllSubscribers.OfType<IComponent>()).OfType<InventoryLeftBehindPane>().First();
        int visible = (int)typeof(InventoryLeftBehindPane).GetProperty("VisibleRows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(loot)!;
        int rows = (int)typeof(InventoryLeftBehindPane).GetProperty("Rows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(loot)!;
        Assert.True(rows > visible, $"{rows} {visible}");
        game.Type(Key.PageDown);
        Assert.Equal(Math.Min(visible, rows - visible), Get<int>(loot, "_firstRow"));
        game.Type(Key.PageUp);
        game.Type(Key.Down);
        Assert.Equal(1, Get<int>(loot, "_firstRow"));
    }

    static void Check(MouseGame game, object list, string field, int page, int last)
    {
        game.Type(Key.Down);
        Assert.Equal(1, Get<int>(list, field));
        game.Type(Key.PageDown);
        Assert.Equal(1 + page, Get<int>(list, field));
        game.Type(Key.End);
        Assert.Equal(last, Get<int>(list, field));
        game.Type(Key.PageUp);
        Assert.Equal(last - page, Get<int>(list, field));
        game.Type(Key.Home);
        game.Type(Key.Up);
        Assert.Equal(0, Get<int>(list, field));
    }

    static List<Dialog> Open(MouseGame game) => game.Game.Windows.OfType<Dialog>().ToList();
    static ShowMessageEvent Words(int count) => new(new LiteralText(string.Join(" ", Enumerable.Range(1, count).Select(x => $"word{x}"))));

    /// <summary>One press, one thing: whoever held Escape a little too long closed the text and got the main menu, and with Enter or the space bar one ran through all pages</summary>
    [GameDataTheory]
    [InlineData("Map.TorontoBegin 31 76")]
    [InlineData(Dungeon)]
    public void AHeldKeyDoesOneThing(string map)
    {
        var game = new MouseGame(map);
        var scene = game.Game.Scene;
        foreach (var key in (Key[])[Key.Escape, Key.Return, Key.Space, Key.KeypadEnter])
        {
            game.Raise(Words(5));
            game.Raise(Words(6));
            game.Frames(2);
            game.Type(key, repeats: 40);
            Assert.Single(Open(game));
            Assert.Equal(scene, game.Game.Scene);
            game.Type(key, repeats: 40);
            Assert.Empty(Open(game));
            Assert.Equal(scene, game.Game.Scene);

            game.Raise(Words(600));
            game.Frames(2);
            var text = ConversationPlayer.Descendants(Open(game).Single()).OfType<UiText>().Single(x => x.MaxScrollOffset > 0);
            game.Type(key, repeats: 40);
            game.Frames(10);
            Assert.Equal(text.PageSize, text.ScrollOffset);
            for (int i = 0; i < 20 && Open(game).Count > 0; i++)
            {
                game.Type(key);
                game.Frames(10);
            }

            Assert.Empty(Open(game));
        }

        // Another press is another thing
        game.Type(Key.Escape, repeats: 40);
        game.Frames(3);
        Assert.Equal(SceneId.MainMenu, game.Game.Scene);
        Assert.Empty(game.Deeds);
    }

    /// <summary>What goes step by step does so as long as the key is held and means the same: not looking down in 3D when the text is gone</summary>
    [GameDataFact]
    public void StepsAreRepeated()
    {
        var game = new MouseGame(Dungeon);
        game.Raise(Words(600));
        game.Frames(2);
        var text = ConversationPlayer.Descendants(Open(game).Single()).OfType<UiText>().Single(x => x.MaxScrollOffset > 0);
        game.Type(Key.Down, repeats: 5);
        Assert.Equal(6 * 9, text.ScrollOffset);

        void key(bool isDown, bool isRepeated) => game.Raise(new UAlbion.Core.Veldrid.Events.KeyboardInputEvent { KeyEvents = [new KeyEvent(0, 0, isDown, isRepeated, Key.PageDown, default, default)], InputEvents = [] });
        key(true, false);
        ((Component)Open(game).Single()).Remove();
        for (int i = 0; i < 20; i++)
            key(true, true);
        key(false, false);
        Assert.Empty(game.Deeds);
        game.Type(Key.PageDown, repeats: 2); // Now it means that
        Assert.Equal(3, game.Deeds.OfType<PartyLook3DEvent>().Count());
    }

    /// <summary>One press is for one window: a text over a list, or over "Examine", takes it alone</summary>
    [GameDataFact]
    public void OnlyTheWindowOnTopGoesAway()
    {
        var game = new MouseGame(Dungeon);
        game.Raise(new InventoryOpenEvent(Base.PartyMember.Tom));
        game.Frames(3);
        foreach (var behind in (Action[])[
            () => _ = game.Exchange.RaiseQueryA(new ListPromptEvent(Base.SystemText.MsgBox_EnterNumber, Enumerable.Range(0, 30).Select(x => new ListPromptOption(new LiteralText($"Line {x}"))).ToList()), null),
            () => _ = game.Exchange.RaiseQueryA(new PartyMemberPromptEvent(new StringId(Base.SystemText.InvMsg_ThisIsAVitalItem)), null),
            () => _ = game.Exchange.RaiseQueryA(new YesNoPromptEvent(new StringId(Base.SystemText.InvMsg_ReallyThrowThisItemAway)), null),
            () => game.Raise(new InventoryExamineEvent(Base.Item.Sword)),
            () => game.Raise(Words(5)),
            () => _ = game.Exchange.RaiseA(new WaitForClickEvent(), null)])
            foreach (var key in (Key[])[Key.Escape, Key.Return, Key.Space, Key.Period])
            {
                var before = Open(game);
                behind();
                game.Frame();
                var window = Open(game).Except(before).Single();
                game.Raise(Words(5));
                game.Frame();
                Assert.Equal(before.Count + 2, Open(game).Count);
                game.Type(key);
                Assert.Equal(before.Append(window), Open(game));
                ((Component)window).Remove();
                game.Frame();
            }

        Assert.Equal(SceneId.Inventory, game.Game.Scene);
    }

    /// <summary>The bars of the lists only showed something</summary>
    [GameDataFact]
    public void TheBarOfAList()
    {
        var game = new MouseGame(Dungeon);
        _ = game.Exchange.RaiseQueryA(new ListPromptEvent(Base.SystemText.MsgBox_EnterNumber, Enumerable.Range(0, 30).Select(x => new ListPromptOption(new LiteralText($"Line {x}"))).ToList()), null);
        game.Frame();
        CheckBar(game, game.Game.Windows.OfType<ListPromptDialog>().Single(), "_first", 20);
        Assert.Single(game.Game.Windows.OfType<ListPromptDialog>()); // Nothing was chosen
        ((Component)game.Game.Windows.OfType<ListPromptDialog>().Single()).Remove();

        var things = Enumerable.Range(0, Inventory.LootSlotCount).Select(_ => new ItemSlot(default).Set(Base.Item.Torch, 1)).ToArray();
        _ = game.Exchange.RaiseA(new ShowBattleLootEvent(things, 0, 0), null);
        game.Frames(5);
        var loot = game.Exchange.AllSubscribers.OfType<IComponent>().Concat(ConversationPlayer.Descendants((IComponent)game.Exchange.Resolve<UAlbion.Game.State.ISceneManager>().ActiveScene)).OfType<InventoryLeftBehindPane>().First();
        int last = (int)typeof(InventoryLeftBehindPane).GetProperty("Rows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(loot)! - (int)typeof(InventoryLeftBehindPane).GetProperty("VisibleRows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(loot)!;
        CheckBar(game, loot, "_firstRow", last);
    }

    static void CheckBar(MouseGame game, object list, string field, int last)
    {
        Rectangle bar = game.Exchange.Resolve<ILayoutManager>().GetLayout().DepthFirstSearch(x => x.Element is ScrollBar).Last().Extents;
        game.Point((bar.X + 1, bar.Bottom - 2));
        game.Click();
        Assert.Equal(last, Get<int>(list, field));
        game.Point((bar.X + 1, bar.Y + 1));
        game.Click();
        Assert.Equal(0, Get<int>(list, field));
    }

    [GameDataFact]
    public void ANumberWithTheArrows()
    {
        var game = new MouseGame(Dungeon);
        var answer = game.Exchange.RaiseQueryA(new NumericPromptEvent((TextId)Base.SystemText.MsgBox_EnterNumber, 1, 30) { Start = 5 }, null);
        game.Frame();
        var window = game.Game.Windows.OfType<NumericPromptDialog>().Single();
        void type(Key key, int expected, int repeats = 0)
        {
            game.Type(key, repeats: repeats);
            Assert.Equal(expected, window.Value);
        }

        type(Key.Up, 6);
        type(Key.Down, 5);
        type(Key.PageUp, 15);
        type(Key.Up, 19, 3);
        type(Key.PageUp, 29);
        type(Key.PageUp, 30);
        type(Key.PageDown, 20);
        type(Key.Num1, 1); // A new number, and not 201
        type(Key.Num2, 12);
        type(Key.Home, 30);
        type(Key.End, 1);
        game.Type(Key.Return);
        Assert.Equal(1, answer.GetResult());
    }

    /// <summary>However far it is, e.g. with a lot of gold</summary>
    [GameDataTheory]
    [InlineData(9999)]
    [InlineData(32767)]
    [InlineData(int.MaxValue)]
    public void ANumberFromEndToEnd(int max)
    {
        var game = new MouseGame(Dungeon);
        _ = game.Exchange.RaiseQueryA(new NumericPromptEvent((TextId)Base.SystemText.MsgBox_EnterNumber, 0, max) { Start = 5 }, null);
        game.Frame();
        var window = game.Game.Windows.OfType<NumericPromptDialog>().Single();
        foreach (var (key, expected) in new[] { (Key.Home, max), (Key.PageDown, max - 10), (Key.End, 0), (Key.PageUp, 10) })
        {
            game.Type(key);
            Assert.Equal(expected, window.Value);
        }
    }

    /// <summary>Enter does what the space bar does, wherever the keys go at the moment</summary>
    [GameDataFact]
    public void EnterGoesOnEverywhere()
    {
        foreach (var mode in Enum.GetValues<InputMode>().Where(x => x is not (InputMode.Question or InputMode.TextEntry or InputMode.Film or InputMode.Console)))
            foreach (var key in (Key[])[Key.Space, Key.Return, Key.KeypadEnter])
            {
                var game = new MouseGame(Dungeon);
                var got = new List<IEvent>();
                game.Raise(new PushInputModeEvent(mode));
                game.Exchange.Attach(new AdHocComponent("keys", x => x.On<DismissMessageEvent>(got.Add)));
                game.Type(key);
                Assert.True(got.Count == 1, $"{mode} {key}");
            }

        // "Examine" in the backpack
        var other = new MouseGame(Dungeon);
        other.Raise(new InventoryOpenEvent(Base.PartyMember.Tom));
        other.Frames(3);
        foreach (var key in (Key[])[Key.Space, Key.Return, Key.KeypadEnter, Key.Escape])
        {
            var before = Open(other);
            other.Raise(new InventoryExamineEvent(Base.Item.Sword));
            other.Frame();
            Assert.Single(Open(other).Except(before));
            if (key == Key.Escape) // Closes the backpack as well, see SceneAndKeysTests
                continue;
            other.Type(key);
            Assert.Equal(before, Open(other));
            Assert.Equal(SceneId.Inventory, other.Game.Scene);
        }
    }
}
