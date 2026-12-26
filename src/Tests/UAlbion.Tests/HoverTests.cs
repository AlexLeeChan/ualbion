using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Combat;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Gui.Status;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// What pointing at something shows - the text in the bar, the light around a button, the pointer - only depends on where the pointer is, and not on where it came
/// from. From one thing in a shop to the next one the name and the price disappeared: the new one wrote its text, and then the old one, on leaving, took it away.
/// </summary>
[Collection(GameDataCollection.Name)]
public class HoverTests
{
    const int Grid = 4; // Points of the original
    static T Field<T>(object from, string name)
    {
        for (var type = from.GetType(); type != null; type = type.BaseType)
            if (type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } field)
                return (T)field.GetValue(from);
        throw new InvalidOperationException($"{from.GetType().Name} has no {name}");
    }

    static MouseGame Start(string map = "Map.TorontoBegin 31 76")
    {
        var game = new MouseGame(map);
        // As in the real game: every screen has a bar of its own, and those of the others hear nothing
        Bar(game).Remove();
        foreach (var id in new[] { SceneId.World2D, SceneId.World3D, SceneId.Inventory, SceneId.Combat, SceneId.Automap })
            ((Container)game.Exchange.Resolve<ISceneManager>().GetScene(id)).Add(new StatusBar());
        foreach (var name in new[] { "Drirr", "Sira", "Mellthas" })
            game.Game.Do("add_party_member PartyMember." + name);
        var tom = game.Game.State.GetSheet(Base.PartySheet.Tom).Inventory;
        ItemId[] things = [Base.Item.GreenHealingPotion, Base.Item.Torch, Base.Item.Sword, Base.Item.Dagger];
        for (int i = 0; i < things.Length; i++)
            ((ItemSlot)tom.Slots[i + 1]).Set(things[i], 1);
        game.Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Tom)));
        return game;
    }

    static StatusBar Bar(MouseGame game) => game.Exchange.AllSubscribers.OfType<StatusBar>().Distinct().Single();
    static string Text(MouseGame game) => string.Concat(((IText)Field<object>(Bar(game), "_hoverSource")).GetBlocks().Select(x => x.Text));

    /// <summary>All that can be seen of where the pointer is</summary>
    static string Look(MouseGame game)
    {
        var lights = new List<string>();
        foreach (var x in game.Exchange.AllSubscribers.OfType<IComponent>().Distinct().OrderBy(x => x.ComponentId))
        {
            switch (x)
            {
                case ButtonFrame { State: not (ButtonState.Normal or ButtonState.Pressed) } frame: lights.Add($"{frame.ComponentId} {frame.State}"); break;
                case UiSpriteElement { Flags: not 0 } sprite when sprite.Parent is StatusBarPortrait: lights.Add($"portrait {sprite.ComponentId} {sprite.Flags}"); break;
                case InventoryExitButton exit: lights.Add($"exit {ConversationPlayer.Descendants(exit).OfType<UiSpriteElement>().First().Id}"); break;
            }
        }

        return $"\"{Text(game)}\" {game.Cursor.CursorId} {string.Join(", ", lights)}";
    }

    /// <summary>For a moment after every change the numbers of everybody run to their new values, and all that time things are told again</summary>
    static void Settle(MouseGame game)
    {
        int changes = 0;
        var counter = new AdHocComponent("changes", x => x.On<InventoryChangedEvent>(_ => changes++));
        game.Exchange.Attach(counter);
        int quiet = 0;
        for (int i = 0; i < 300 && quiet < 10; i++)
        {
            int last = changes;
            System.Threading.Thread.Sleep(10);
            game.Frame();
            quiet = last == changes ? quiet + 1 : 0;
        }

        counter.Remove();
        Assert.Equal(10, quiet);
    }

    static void Leave(MouseGame game) => game.Point((-900, -900));

    static string LookAnew(MouseGame game, (int, int) place)
    {
        Leave(game);
        game.Point(place);
        return Look(game);
    }

    static void Ask<T>(MouseGame game, IQueryEvent<T> e) => _ = game.Exchange.RaiseQueryA(e, null);
    static void Begin(MouseGame game, string e) => _ = game.Exchange.RaiseA(Event.Parse(e, out _), null);

    static readonly Dictionary<string, Action<MouseGame>> Screens = new()
    {
        ["shop"] = g => { g.Raise(new DataChangeEvent(Base.Target.Everyone, ChangeProperty.Gold, NumericOperation.AddAmount, 900)); g.Raise(new MerchantEvent(Base.Merchant.Wania, Base.PartyMember.Tom, 100)); },
        ["chest"] = g => { Begin(g, "chest Chest.Unknown1_Empty Item.Pistol 0 255 255"); },
        ["locked door"] = g => Begin(g, "door Door.HClan_HunterClanKey Item.HunterClanKey 100 255 255"),
        ["backpack"] = g => g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)),
        ["backpack 2"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Raise(new InventorySetPageEvent(InventoryPage.Stats)); },
        ["backpack 3"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Raise(new InventorySetPageEvent(InventoryPage.Misc)); },
        ["something in the hand"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Raise(new InventoryPickupEvent(1, new InventoryId((PartyMemberId)Base.PartyMember.Tom), (ItemSlotId)3)); },
        ["details of a thing"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Raise(new InventoryExamineEvent(Base.Item.Sword) { Slot = g.Game.Party.Leader.Effective.Inventory.Slots[3] }); },
        ["positions"] = g => { g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); g.Raise(new ShowCombatPositionsDialogEvent()); },
        ["things after a fight"] = g => _ = g.Exchange.RaiseA(new ShowBattleLootEvent([new ItemSlot(default).Set(Base.Item.Sword, 1), new ItemSlot(default).Set(Base.Item.Torch, 7), new ItemSlot(default).Set(Base.Item.Dagger, 7)], 50, 3), null),
        ["much after a fight"] = g => _ = g.Exchange.RaiseA(new ShowBattleLootEvent(Enumerable.Range(0, 70).Select(x => new ItemSlot(default).Set(x % 13 < 6 ? Base.Item.Sword : Base.Item.Dagger, 1)).ToList(), 50, 3), null),
        ["fight"] = g => g.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)),
        ["who"] = g => Ask(g, new PartyMemberPromptEvent(new StringId(Base.SystemText.InvMsg_WhoShouldDrinkThis)) { Refusals = new Dictionary<PartyMemberId, TextId> { [Base.PartyMember.Sira] = Base.SystemText.Misc_IsTooHurtToBeHealed } }),
        ["which thing"] = g => Ask(g, ItemPromptEvent.ForThingsOf(g.Game.Party.Leader.Effective.Inventory, new StringId(Base.SystemText.InvMsg_TakeHowManyItems))),
        ["list"] = g => Ask(g, new ListPromptEvent(Base.SystemText.MsgBox_EnterNumber, Enumerable.Range(0, 14).Select(x => new ListPromptOption(new LiteralText($"Line {x}"))).ToList())),
        ["spells"] = g => {
            var magic = g.Game.State.GetSheet(Base.PartySheet.Sira).Magic;
            foreach (var spell in Enumerable.Range(1, 30).Select(x => new SpellId(AssetType.Spell, x)).Where(x => !magic.KnownSpells.Contains(x)))
                magic.KnownSpells.Add(spell);
            g.Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Sira))); g.Raise(new UAlbion.Game.Magic.ShowMagicMenuEvent(Base.PartyMember.Sira)); },
        ["number"] = g => Ask(g, new ItemQuantityPromptEvent(new StringId(Base.SystemText.InvMsg_TakeHowManyItems), (SpriteId)Base.ItemGfx.ItemSprites, 3, 11, false)),
        ["question"] = g => Ask(g, new YesNoPromptEvent(new StringId(Base.SystemText.InvMsg_ReallyThrowThisItemAway))),
        ["main menu"] = g => g.Exchange.Attach(new MainMenuLogic()).Attach(new MainMenu()),
        ["options"] = g => g.Exchange.Attach(new OptionsMenu()),
        ["extras"] = g => g.Exchange.Attach(new ExtrasMenu()),
        ["saved games"] = g => g.Exchange.Attach(new PickSaveSlotMenu(true, Base.SystemText.MainMenu_SaveOnWhichPosition, 1)),
        ["menu of a portrait"] = g => { g.Point((18, 215)); g.Click(Veldrid.Sdl2.MouseButton.Right); },
        ["talk"] = g => Begin(g, "start_dialogue NpcSheet.Riko"),
        ["map in 2D"] = _ => { },
    };

    public static TheoryData<string> ScreenNames => new(Screens.Keys.Append("town in 3D").Append("dungeon map"));

    static MouseGame Open(string screen)
    {
        MouseGame game;
        if (screen is "town in 3D" or "dungeon map")
        {
            game = Start("Map.Jirinaar 45 54");
            var known = Field<Automap>(game.Exchange.Resolve<IAutomapper>(), "_known"); // The party has been everywhere, so there is a lot to point at
            for (int y = 1; y < known.Height; y++)
                for (int x = 1; x < known.Width; x++)
                    known.Set(x, y, true);
            if (screen == "dungeon map")
            {
                var scene = (Container)game.Exchange.Resolve<ISceneManager>().GetScene(SceneId.Automap);
                if (!ConversationPlayer.Descendants(scene).OfType<AutomapScreen>().Any())
                    scene.Add(new AutomapScreen());
                game.Game.Do("show_automap");
            }
        }
        else
        {
            game = Start();
            Screens[screen](game);
        }

        game.Frames(3);
        return game;
    }

    /// <summary>The parts of the screen: for each point of a grid what lies there</summary>
    static Dictionary<(int X, int Y), string> Parts(MouseGame game)
    {
        var result = new Dictionary<(int, int), string>();
        var hits = new List<Selection>();
        for (int y = 2; y < 240; y += Grid)
            for (int x = 2; x < 360; x += Grid)
            {
                hits.Clear();
                game.Exchange.Resolve<ISelectionManager>().CastRayFromScreenSpace(hits, game.Window.NormToPixel(game.Window.UiToNorm(new Vector2(x + 0.5f, y + 0.5f))), false, false);
                result[(x, y)] = string.Join(' ', hits.Select(h => h.Target).OfType<UiElement>().Select(c => c.ComponentId));
            }

        return result;
    }

    [GameDataTheory]
    [MemberData(nameof(ScreenNames))]
    public void ItOnlyDependsOnWhereThePointerIs(string screen)
    {
        var game = Open(screen);
        var parts = Parts(game);
        var steps = new List<((int X, int Y) From, (int X, int Y) To)>();
        var known = new HashSet<(string, string)>();
        foreach (var ((x, y), part) in parts)
            foreach (var other in new[] { (x + Grid, y), (x, y + Grid) })
                if (parts.TryGetValue(other, out var next) && next != part)
                {
                    if (known.Add((part, next))) steps.Add(((x, y), other));
                    if (known.Add((next, part))) steps.Add((other, (x, y)));
                }

        // A quick hand leaves out what lies between
        var places = parts.GroupBy(x => x.Value).Select(x => x.First().Key).ToList();
        for (int i = 0; i < places.Count; i++)
            steps.Add((places[i], places[(i * 7 + 3) % places.Count]));

        var anew = new Dictionary<(int, int), string>();
        var wrong = new List<string>();
        int texts = 0;
        foreach (var (from, to) in steps)
        {
            if (!anew.TryGetValue(to, out var expected))
                anew[to] = expected = LookAnew(game, to);
            LookAnew(game, from);
            game.Point(to);
            var now = Look(game);
            if (now != expected)
                wrong.Add($"{from} > {to}: {now} instead of {expected}");
            texts += expected.StartsWith("\"\"", StringComparison.Ordinal) ? 0 : 1;
        }

        Assert.True(wrong.Count == 0, $"{screen}: {wrong.Count} of {steps.Count} steps\n{string.Join('\n', wrong.Take(12))}");
        if (screen is "shop" or "chest" or "backpack" or "backpack 2" or "fight" or "who" or "which thing" or "spells" or "positions" or "things after a fight" or "something in the hand" or "map in 2D" or "dungeon map")
            Assert.True(texts > 5, $"{screen}: only {texts} texts");
    }

    static InventorySlotId Tom(int slot) => new(new InventoryId((PartyMemberId)Base.PartyMember.Tom), (ItemSlotId)slot);
    static (int, int) Slot(MouseGame game, InventoryType type, int n) => game.Find(x => x is Button && FindSlot(x) is { } slot && Field<InventorySlotId>(slot, "_id") is var id && id.Id.Type == type && (int)id.Slot == n);

    static LogicalInventorySlot FindSlot(IComponent x)
    {
        while (x != null && x is not LogicalInventorySlot)
            x = (x as Component)?.Parent;
        return (LogicalInventorySlot)x;
    }

    /// <summary>Something happens while the pointer stands still. Name, screen, where the pointer is, what happens</summary>
    static readonly Dictionary<string, (string Screen, Func<MouseGame, (int, int)> Where, Action<MouseGame> What)> Changes = new()
    {
        ["the last one is bought"] = ("shop", g => Slot(g, InventoryType.Merchant, 3), g =>
        {
            var id = new InventoryId(InventoryType.Merchant, (ushort)((MerchantId)Base.Merchant.Wania).Id);
            for (int i = 0; i < 40; i++) { g.Raise(new InventorySellEvent(id, (ItemSlotId)3)); g.Raise(new RespondEvent(1)); g.Raise(new DismissMessageEvent()); }
        }),
        ["taken into the hand"] = ("backpack", g => Slot(g, InventoryType.Player, 3), g => g.Click()),
        ["put down"] = ("something in the hand", g => Slot(g, InventoryType.Player, 3), g => { g.Click(); g.Frames(20); }),
        ["swapped"] = ("something in the hand", g => Slot(g, InventoryType.Player, 4), g => { g.Click(); g.Frames(20); }),
        ["thrown away"] = ("backpack", g => Slot(g, InventoryType.Player, 3), g => { g.Raise(new InventoryDiscardEvent(0, 0, Tom(3).Id, (ItemSlotId)3)); g.Raise(new RespondEvent(1)); g.Frames(60); }),
        ["drunk"] = ("backpack", g => Slot(g, InventoryType.Player, 1), g => { _ = g.Exchange.RaiseA(new DrinkItemEvent(Tom(1)), null); g.Frame(); g.Raise(new RespondEvent(1)); for (int i = 0; i < 5; i++) { g.Raise(new DismissMessageEvent()); g.Frame(); } }),
        ["another person"] = ("backpack", g => Slot(g, InventoryType.Player, 3), g => g.Raise(new InventoryOpenEvent(Base.PartyMember.Drirr))),
        ["another page"] = ("backpack 2", _ => (60, 60), g => g.Raise(new InventorySetPageEvent(InventoryPage.Misc))),
        ["the screen is closed"] = ("backpack", g => Slot(g, InventoryType.Player, 3), g => g.Raise(new InventoryCloseEvent())),
        ["the shop is closed"] = ("shop", g => Slot(g, InventoryType.Merchant, 3), g => g.Raise(new InventoryCloseEvent())),
        ["the door is left"] = ("locked door", g => g.Find(x => x is Button && IsInLock(x)), g => g.Raise(new InventoryCloseEvent())),
        ["the positions are left"] = ("positions", _ => (126, 50), g => g.Raise(new InventoryOpenEvent(Base.PartyMember.Drirr))),
        ["a position is taken"] = ("positions", _ => (126, 50), g => { g.Click(); g.Frames(5); }),
        ["a window comes"] = ("backpack", g => Slot(g, InventoryType.Player, 3), g => Ask(g, new YesNoPromptEvent(new StringId(Base.SystemText.InvMsg_ReallyThrowThisItemAway)))),
        ["a window comes and goes"] = ("backpack", g => Slot(g, InventoryType.Player, 3), g => { g.Raise(new ShowMessageEvent(Base.SystemText.InvMsg_ThisIsAVitalItem)); g.Frames(2); g.Raise(new DismissMessageEvent()); }),
        ["a menu comes and goes"] = ("backpack", g => Slot(g, InventoryType.Player, 3), g => { g.Click(Veldrid.Sdl2.MouseButton.Right); g.Frames(3); g.Raise(new CloseWindowEvent()); }),
        ["a question is answered"] = ("who", _ => (142, 62), g => g.Raise(new RespondEvent(2))),
        ["the spells are scrolled"] = ("spells", _ => (230, 86), g => { for (int i = 0; i < 3; i++) g.Raise(new ScrollWindowEvent(1, 0)); }),
        // There over the bar. The letters of a row are made anew, and what the pointer was on is gone then
        ["the names of spells are scrolled"] = ("spells", _ => (180, 86), g => g.Raise(new ScrollWindowEvent(3, 0))),
        ["the things are scrolled"] = ("much after a fight", _ => (34, 46), g => g.Raise(new ScrollWindowEvent(1, 0))),
        ["somebody is hurt"] = ("map in 2D", _ => (18, 215), g => g.Raise(new DataChangeEvent(Base.PartyMember.Tom, ChangeProperty.Health, NumericOperation.SubtractAmount, 3))),
        ["a fight begins"] = ("map in 2D", _ => (18, 215), g => g.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon))),
        ["the fight is over"] = ("fight", g => g.Find(x => x is Button && FindTile(x) is { } tile && Field<int>(tile, "_tileIndex") == 21), g => g.Raise(new UAlbion.Game.Combat.EndCombatEvent(UAlbion.Game.Combat.CombatResult.Retreat))),
        ["somebody leaves"] = ("map in 2D", _ => (46, 215), g => { Begin(g, "remove_party_member PartyMember.Drirr"); for (int i = 0; i < 9; i++) { g.Raise(new DismissMessageEvent()); g.Frame(); } }),
        ["the language is another one"] = ("backpack", g => Slot(g, InventoryType.Player, 3), g => g.Raise(new SetLanguageEvent(Base.Language.German))),
    };

    /// <summary>The menu of the view has gone, and what it covered on the map is told all the same. Pointing from outside is no help here: at the edges the map scrolls</summary>
    [GameDataFact]
    public void TheMapTellsWhatLiesUnderTheMenu()
    {
        var game = Open("town in 3D");
        var scene = (Container)game.Exchange.Resolve<ISceneManager>().GetScene(SceneId.Automap);
        if (!ConversationPlayer.Descendants(scene).OfType<AutomapScreen>().Any())
            scene.Add(new AutomapScreen());

        game.Point((180, 100));
        game.Game.Do("show_automap");
        game.Frames(3);
        var place = Enumerable.Range(0, 16 * 30).Select(i => (45 + i % 30 * 9, 28 + i / 30 * 9)).First(p => { game.Point(p); game.Frames(2); return Text(game).Length > 0; });
        var text = Text(game);
        game.Game.Do("show_automap");
        game.Point(place);
        game.Click(Veldrid.Sdl2.MouseButton.Right);
        game.Frames(3);
        Assert.Equal("", Text(game));
        game.Game.Do("show_automap");
        game.Frames(3);
        Assert.Equal(text, Text(game));
    }

    /// <summary>Why something wasn't possible is told in the same line. It mustn't disappear because of what happens under the pointer at the same time</summary>
    [GameDataTheory]
    [InlineData("nothing there")]
    [InlineData("something changes")]
    [InlineData("its window goes away")]
    public void AReasonStays(string when)
    {
        var game = Open(when == "its window goes away" ? "question" : "backpack");
        LookAnew(game, when == "its window goes away" ? game.Find(x => x is Button) : Slot(game, InventoryType.Player, when == "nothing there" ? 20 : 3));
        Settle(game);
        if (when == "its window goes away")
            game.Raise(new RespondEvent(2));
        if (when == "something changes")
            game.Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Tom)));

        game.Raise(new HoverTextEvent(new LiteralText("No room")));
        game.Frames(5);
        Assert.Equal("No room", Text(game));
    }

    /// <summary>Windows and the menus empty the line when they close, also those that lie beside the pointer</summary>
    [GameDataFact]
    public void AnEmptiedLineIsWrittenAgain()
    {
        var game = Open("backpack");
        Settle(game);
        var before = LookAnew(game, Slot(game, InventoryType.Player, 3));
        Assert.StartsWith("\"sword\"", before, StringComparison.Ordinal);
        game.Raise(new HoverTextEvent(null));
        Assert.Equal("", Text(game));
        game.Frame();
        Assert.Equal(before, Look(game));
    }

    /// <summary>Every screen has its own bar, and that of the backpack sleeps as long as the map is there</summary>
    [GameDataFact]
    public void ABarThatComesBackIsEmpty()
    {
        var game = Open("backpack");
        Settle(game);
        LookAnew(game, (270, 232));
        var bar = Bar(game);
        game.Raise(new HoverTextEvent(new LiteralText("No room")));
        Assert.Equal("No room", Text(game));
        bar.IsActive = false;
        game.Frame();
        bar.IsActive = true;
        Assert.Equal("", Text(game));
    }

    /// <summary>What was told in a screen when it was left isn't there when it comes back. In the running game there are several bars</summary>
    [GameDataTheory]
    [InlineData("the shop, then the backpack")]
    [InlineData("the backpack by its exit, twice")]
    [InlineData("a portrait, then the backpack")]
    [InlineData("a portrait, then a fight")]
    public void AScreenComesBackWithoutItsOldText(string way)
    {
        (int, int) nowhere = (270, 232);
        var game = Open(way.StartsWith("the shop", StringComparison.Ordinal) ? "shop" : way.StartsWith("the backpack", StringComparison.Ordinal) ? "backpack" : "map in 2D");
        Settle(game);
        var first = Bar(game);
        LookAnew(game, way[..5] switch { "the s" => Slot(game, InventoryType.Merchant, 3), "the b" => game.Find(x => x is InventoryExitButton), _ => (18, 215) });
        Assert.NotEqual("", Text(game));
        if (way.StartsWith("the backpack", StringComparison.Ordinal))
            game.Click();
        else if (way.EndsWith("a fight", StringComparison.Ordinal))
            game.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon));
        else
            game.Raise(way.StartsWith("the shop", StringComparison.Ordinal) ? new InventoryCloseEvent() : new InventoryOpenEvent(Base.PartyMember.Tom));

        game.Frames(3);
        Assert.NotSame(first, Bar(game));
        game.Point(nowhere);
        game.Frames(3);
        if (way.StartsWith("the", StringComparison.Ordinal))
            game.Raise(new InventoryOpenEvent(Base.PartyMember.Tom));
        else if (way.EndsWith("a fight", StringComparison.Ordinal))
            game.Raise(new UAlbion.Game.Combat.EndCombatEvent(UAlbion.Game.Combat.CombatResult.Retreat));
        else
            game.Raise(new InventoryCloseEvent());

        game.Frames(5);
        Assert.Same(first, Bar(game));
        Assert.Equal("", Text(game));
    }

    [GameDataTheory]
    [InlineData("backpack")]
    [InlineData("shop")]
    public void AReasonStaysInItsScreen(string screen)
    {
        var game = Open(screen);
        game.Point((270, 232)); // Nothing is there, on the map neither
        Settle(game);
        game.Raise(new HoverTextEvent(new LiteralText("No room")));
        game.Frames(3);
        Assert.Equal("No room", Text(game));
        game.Raise(new InventoryCloseEvent());
        game.Frames(3);
        Assert.Equal("", Text(game));
        Assert.Null(Field<object>(game.Exchange.AllSubscribers.OfType<HoverKeeper>().First(), "_shown")); // Otherwise nothing would be told again, for the sake of a reason that nobody sees
    }

    /// <summary>During a round the window of the fight is switched off. Meanwhile the pointer goes elsewhere</summary>
    [GameDataTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void NothingStaysLitAfterARound(bool isButton)
    {
        var game = Open("fight");
        Settle(game);
        var dark = LookAnew(game, (270, 232));
        bool IsTile(IComponent x) => x is Button && FindTile(x) is { } tile && Field<int>(tile, "_tileIndex") == 21;
        var place = isButton ? game.Find(x => x == Field<Button>(game.Exchange.AllSubscribers.OfType<CombatDialog>().First(), "_startRoundButton")) : game.Find(IsTile);
        Assert.NotEqual(dark, LookAnew(game, place));
        game.Raise(new CombatDialog.ShowCombatDialogEvent(false));
        game.Frames(3);
        game.Point((270, 232));
        game.Frames(3);
        game.Raise(new CombatDialog.ShowCombatDialogEvent(true));
        game.Frames(1);
        Assert.Equal(dark, Look(game));
        Assert.NotEqual(dark, LookAnew(game, place));
    }

    static bool IsInLock(IComponent x)
    {
        while (x != null && x is not InventoryLockPane)
            x = (x as Component)?.Parent;
        return x != null;
    }

    static LogicalCombatTile FindTile(IComponent x)
    {
        while (x != null && x is not LogicalCombatTile)
            x = (x as Component)?.Parent;
        return (LogicalCombatTile)x;
    }

    public static TheoryData<string> ChangeNames => new(Changes.Keys);

    [GameDataTheory]
    [MemberData(nameof(ChangeNames))]
    public void ItIsRightWhenSomethingChangesUnderThePointer(string name)
    {
        var (screen, where, what) = Changes[name];
        var game = Open(screen);
        var place = where(game);
        Settle(game);
        var before = LookAnew(game, place);
        what(game);
        game.Frames(3);
        var now = Look(game);
        Assert.True(LookAnew(game, place) is var anew && now == anew, $"{name}: {now} instead of {anew}, before {before}");
        Assert.True(now != before || name is "a fight begins" or "a window comes and goes" or "a menu comes and goes", $"{name}: nothing has changed, {now}");
    }
}
