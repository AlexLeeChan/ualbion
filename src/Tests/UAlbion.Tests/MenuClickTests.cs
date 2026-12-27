using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Combat;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// Whoever opens a small menu and clicks beside it wants to get rid of it, and windows that only inform go away with a click anywhere on the screen
/// </summary>
[Collection(GameDataCollection.Name)]
public class MenuClickTests
{
    const string Town = "Map.TorontoBegin 31 76", Dungeon = "Map.Drinno 32 8";
    static Rectangle PlaceOf(MouseGame game, Func<IUiElement, bool> isIt) => game.Exchange.Resolve<ILayoutManager>().GetLayout().DepthFirstSearch(x => x.Element != null && isIt(x.Element)).Last().Extents;
    static (int, int) Middle(Rectangle x) => (x.X + x.Width / 2, x.Y + x.Height / 2);
    static ReadOnlyItemSlot InHand(MouseGame game) => game.Exchange.Resolve<IInventoryManager>().ItemInHand;

    static void Fill(MouseGame game)
    {
        var things = ((UAlbion.Formats.Assets.Sheets.CharacterSheet)game.Game.State.GetSheet(Base.PartySheet.Tom)).Inventory;
        things.Slots[0].Set(Base.Item.Sword, 1);
        things.Slots[1].Set(Base.Item.Torch, 1);
        things.Gold.Set(AssetId.Gold, 100);
        game.Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Tom)));
    }

    static readonly System.Reflection.FieldInfo SlotId = typeof(LogicalInventorySlot).GetField("_id", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
    static (int, int) SlotPlace(MouseGame game, ItemSlotId slot) => game.Find(x => x is Button && SlotOf(x) is { } own && SlotId!.GetValue(own) is InventorySlotId id && id.Slot == slot && id.Id.Type == InventoryType.Player);
    static LogicalInventorySlot SlotOf(IComponent x) => x switch { null => null, LogicalInventorySlot slot => slot, _ => SlotOf((x as Component)?.Parent) };
    static (int, int) SlotPlace(MouseGame game, int number) => SlotPlace(game, (ItemSlotId)number);

    static void OpenBackpack(MouseGame game)
    {
        Fill(game);
        game.Raise(new InventoryOpenEvent(Base.PartyMember.Tom));
        game.Frames(20);
    }

    static readonly Dictionary<string, (string Map, Func<MouseGame, (int, int)> Prepare)> Menus = new()
    {
        ["thing"] = (Town, x => { OpenBackpack(x); return SlotPlace(x, 0); }),
        ["thing in a chest"] = (Town, x =>
        {
            Fill(x);
            _ = x.Exchange.RaiseA((IEvent)Event.Parse("chest Chest.Unknown1_Empty Item.Pistol 0 255 255", out _), null);
            x.Frames(20);
            return SlotPlace(x, 0);
        }),
        ["gold"] = (Town, x => { OpenBackpack(x); return SlotPlace(x, ItemSlotId.Gold); }),
        ["portrait"] = (Town, _ => (18, 215)),
        ["portrait in the backpack"] = (Town, x => { OpenBackpack(x); return (18, 215); }),
        ["portrait in 3D"] = (Dungeon, _ => (18, 215)),
        ["map"] = (Town, _ => (180, 100)),
        ["dungeon"] = (Dungeon, _ => (180, 100)),
        ["square with somebody"] = (Town, x => Fight(x, true)),
        ["empty square"] = (Town, x => Fight(x, false)),
    };

    static (int, int) Fight(MouseGame game, bool isTaken)
    {
        game.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon));
        game.Frames(60);
        int own = game.Exchange.Resolve<UAlbion.Game.State.IGameState>().GetCombatPositionForPlayer(Base.PartyMember.Tom) ?? 0;
        return game.Find(x => x.ToString() == $"CombatTile:{(isTaken ? own : 18 + (own - 18 + 7) % 12)}");
    }

    public static TheoryData<string> AllMenus => [.. Menus.Keys];

    [GameDataTheory]
    [MemberData(nameof(AllMenus))]
    public void AClickBesideAMenuOnlyClosesIt(string name)
    {
        var (map, prepare) = Menus[name];
        var game = new MouseGame(map);
        var opener = prepare(game);
        void open()
        {
            game.Point(opener);
            game.Click(MouseButton.Right);
            game.Frames(3);
            Assert.True(game.IsMenuOpen, "It doesn't open");
        }

        open();
        var menu = PlaceOf(game, x => x is DialogFrame { Parent: ContextMenu });
        game.Point((menu.X + menu.Width / 2, menu.Y + 8)); // The heading
        game.Click();
        Assert.True(game.IsMenuOpen);
        game.Click(MouseButton.Right); // As in the original
        Assert.False(game.IsMenuOpen);

        var scene = game.Game.Scene;
        var windows = game.Game.Windows.ToList();
        var (position, direction) = (game.Game.Party.Leader.GetPosition(), game.Exchange.Resolve<UAlbion.Core.Visual.ICameraProvider>().Camera.LookDirection);
        var wrong = new List<string>();
        foreach (var place in MouseGame.Places.Append(name.StartsWith("thing", StringComparison.Ordinal) ? SlotPlace(game, 1) : (150, 150)).Where(x => !menu.Contains(x.Item1, x.Item2)))
            foreach (var button in (MouseButton[])[MouseButton.Left, MouseButton.Right])
            {
                open();
                game.Point(place);
                game.Deeds.Clear();
                game.Press(button);
                bool isClosed = !game.IsMenuOpen;
                game.Frames(5);
                game.Release(button);
                game.Frames(10);
                bool isAsBefore = !game.IsMenuOpen && scene == game.Game.Scene && windows.SequenceEqual(game.Game.Windows) && InHand(game).Item.IsNone
                    && position == game.Game.Party.Leader.GetPosition() && direction == game.Exchange.Resolve<UAlbion.Core.Visual.ICameraProvider>().Camera.LookDirection;
                if (!isClosed || !isAsBefore || game.Deeds.Count > 0)
                    wrong.Add($"{button} at {place}: {(isClosed ? "closed" : "still open")}, {(isAsBefore ? "" : "something has changed, ")}{string.Join(", ", game.Deeds.Take(3))}");
                if (game.IsMenuOpen)
                    game.Raise(new CloseWindowEvent());
            }

        Assert.True(wrong.Count == 0, $"{name}, {wrong.Count}: {string.Join("\n", wrong.Take(8))}");
    }

    /// <summary>The first click closes the menu, the second one does what it does without a menu</summary>
    [GameDataFact]
    public void TheSecondClickCounts()
    {
        var game = new MouseGame(Town);
        OpenBackpack(game);
        game.Point(SlotPlace(game, 0));
        game.Click(MouseButton.Right);
        Assert.True(game.IsMenuOpen);
        game.Point(SlotPlace(game, 22)); // Nothing is there
        game.Click();
        Assert.False(game.IsMenuOpen);
        game.Point(SlotPlace(game, 0));
        game.Click();
        game.Frames(30); // It could be a double click
        Assert.Equal((ItemId)Base.Item.Sword, InHand(game).Item);
    }

    /// <summary>What an entry does is not lost</summary>
    [GameDataFact]
    public void TheEntriesStillWork()
    {
        var game = new MouseGame(Town);
        OpenBackpack(game);
        Examine(game);
        Assert.False(game.IsMenuOpen);
        Assert.Single(game.Game.Windows.OfType<InventoryDetailsDialog>());
    }

    static void Examine(MouseGame game)
    {
        game.Point(SlotPlace(game, 0));
        game.Click(MouseButton.Right);
        var entry = ConversationPlayer.Descendants(game.Menu).OfType<Button>().ElementAt(1);
        game.Point(game.Find(x => x == entry));
        game.Click();
        game.Frames(3);
    }

    // Windows

    static readonly HashSet<Type> OnlyInform = [typeof(TextDialog), typeof(ConversationTextWindow), typeof(InvisibleWaitForClickDialog), typeof(InventoryDetailsDialog), typeof(InventoryMoreDetailsDialog)];

    /// <summary>Who wants an answer or a choice, or is a screen or a part of one. A new window has to be put into one of the two lists</summary>
    static readonly string[] NeedsAnAnswer =
    [
        "AutomapScreen", "ClockWidget", "CombatDialog", "CombatPositionDialog", "Compass", "ContextMenu", "ConversationOptionsWindow", "ConversationParticipantLabel", "ConversationTopicWindow",
        "ExtrasMenu", "HdSign", "InventoryScreen", "ItemPromptDialog", "ListPromptDialog", "LoadMapPromptDialog", "MainMenu", "ModernExtrasMenu", "ModernMainMenu", "ModernOptionsMenu", "ModernSaveMenu", "MonsterEye",
        "NumericPromptDialog", "OptionsMenu", "PartyMemberPromptDialog", "PickSaveSlotMenu", "SpellPromptDialog", "StatusBar", "TextPromptDialog", "VersionText", "YesNoMessageBox"
    ];

    [Fact]
    public void EveryWindowIsKnown() => Assert.Equal(NeedsAnAnswer.Concat(OnlyInform.Select(x => x.Name)).Order(StringComparer.Ordinal),
        typeof(Dialog).Assembly.GetTypes().Where(x => x.IsSubclassOf(typeof(Dialog)) && !x.IsAbstract && x != typeof(ModalDialog)).Select(x => x.Name).Order(StringComparer.Ordinal));

    /// <summary>The window for "Examine", and the second one of what magic has found out. A click closes the one in front and touches nothing in the backpack</summary>
    [GameDataTheory]
    [InlineData(MouseButton.Left)]
    [InlineData(MouseButton.Right)]
    public void AnExaminedThingGoesAwayWithAClickAnywhere(MouseButton button)
    {
        var game = new MouseGame(Town);
        OpenBackpack(game);
        foreach (var place in MouseGame.Places.Append((180, 100)))
        {
            game.Raise(new InventoryExamineEvent(Base.Item.Sword) { Slot = new ItemSlot(default).Set(Base.Item.Sword, 1, ItemSlotFlags.ExtraInfo) });
            game.Frame();
            var more = ConversationPlayer.Descendants(Assert.Single(game.Game.Windows.OfType<InventoryDetailsDialog>())).OfType<Button>().Last();
            game.Point(game.Find(x => x == more));
            game.Click();
            game.Frame();
            Assert.Single(game.Game.Windows.OfType<InventoryMoreDetailsDialog>());

            game.Point(place);
            game.Click(button);
            game.Frames(3);
            Assert.True(!game.Game.Windows.OfType<InventoryMoreDetailsDialog>().Any() && game.Game.Windows.OfType<InventoryDetailsDialog>().Any(), $"{place}, the second: {string.Join(", ", game.Game.Windows)}");
            game.Click(button);
            game.Frames(3);
            Assert.True(!game.Game.Windows.OfType<ModalDialog>().Any(), $"{place}, the first");
            Assert.True(InHand(game).Item.IsNone && !game.IsMenuOpen && game.Game.Scene == UAlbion.Game.Scenes.SceneId.Inventory, $"{place}");
        }

        // Escape closes it as well, and not the backpack behind it
        game.Raise(new InventoryExamineEvent(Base.Item.Sword));
        game.Frame();
        game.Raise(new InventoryCloseEvent());
        game.Frames(3);
        Assert.False(game.Game.Windows.OfType<ModalDialog>().Any());
        Assert.Equal(UAlbion.Game.Scenes.SceneId.Inventory, game.Game.Scene);
    }

    /// <summary>Whoever clicks on the scroll bar of a long text wants to scroll, and can drag it as well</summary>
    [GameDataFact]
    public void TheScrollBarScrolls()
    {
        var game = new MouseGame(Town);
        game.Raise(new ShowMessageEvent(new LiteralText(string.Join(" ", Enumerable.Range(1, 400).Select(x => $"word{x}")))));
        game.Frames(3);
        var text = ConversationPlayer.Descendants(game.Game.Windows.OfType<TextDialog>().Single()).OfType<UiText>().Single(x => x.MaxScrollOffset > 0);
        var bar = PlaceOf(game, x => x is ScrollBar);
        game.Point((bar.X + 2, bar.Bottom - 3));
        game.Click();
        Assert.Equal(text.MaxScrollOffset, text.ScrollOffset);
        game.Point((bar.X + 2, bar.Y + 2));
        game.Press();
        Assert.Equal(0, text.ScrollOffset);
        game.Point((bar.X + 2, bar.Y + bar.Height / 2));
        Assert.InRange(text.ScrollOffset, text.MaxScrollOffset / 4, text.MaxScrollOffset * 3 / 4);
        game.Release();
        int middle = text.ScrollOffset;
        game.Point((bar.X + 2, bar.Y + 2));
        Assert.Equal(middle, text.ScrollOffset);
        game.Point((100, 100)); // Everywhere else it goes on by a page, and nothing is lost
        game.Click();
        game.Frames(10);
        Assert.Equal(Math.Min(text.MaxScrollOffset, middle + text.PageSize), text.ScrollOffset);
        Assert.Single(game.Game.Windows.OfType<TextDialog>());
    }

    /// <summary>Those that want an answer stay where they are when somebody clicks beside them</summary>
    [GameDataFact]
    public void QuestionsStay()
    {
        var game = new MouseGame(Town);
        foreach (var ask in (Action[])[
            () => _ = game.Exchange.RaiseQueryA(new YesNoPromptEvent(new StringId(Base.SystemText.InvMsg_ReallyThrowThisItemAway)), null),
            () => _ = game.Exchange.RaiseQueryA(new NumericPromptEvent((TextId)Base.SystemText.MsgBox_EnterNumber, 0, 9999), null),
            () => _ = game.Exchange.RaiseQueryA(new TextPromptEvent(), null),
            () => _ = game.Exchange.RaiseQueryA(new PartyMemberPromptEvent(new StringId(Base.SystemText.InvMsg_ThisIsAVitalItem)), null)])
        {
            ask();
            game.Frame();
            var window = game.Game.Windows.OfType<ModalDialog>().Single();
            foreach (var place in ((int, int)[])[(5, 5), (18, 215), (350, 100), (-20, 100)])
            {
                game.Point(place);
                game.Click();
            }

            Assert.True(window.IsSubscribed, $"{window}");
            window.Remove();
        }
    }
}
