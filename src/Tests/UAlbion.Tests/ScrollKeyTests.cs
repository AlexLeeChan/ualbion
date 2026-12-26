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
}
