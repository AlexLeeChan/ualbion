using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.Gui.Status;
using UAlbion.Game.Scenes;
using UAlbion.Game.Tests;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// The window changes its size while something is open: to the full screen, back, or drawn larger with the mouse. Everything has to stand there as if it had been
/// opened in the new size. With the options open the frame around them stayed as narrow as before
/// </summary>
[Collection(GameDataCollection.Name)]
public class ResizeTests
{
    // The first two are a maximised window and the full screen of the same monitor. Both are drawn with the same scale
    static readonly (int Width, int Height)[] Sizes =
    [
        (1920, 1009), (1920, 1080), (1920, 971), (1440, 960), (1920, 1080), (1440, 960), (2560, 1440), (3840, 2160), (3840, 2050), (1366, 768), (1920, 1200), (3440, 1440), (1366, 705), (720, 480),
        (900, 700), (903, 700), (910, 701), (960, 701), (1000, 640), (1001, 620) // Drawn with the mouse
    ];

    readonly HeadlessGame _game = new(true);
    IComponent _attached;
    void Raise(IEvent e) => _game.Exchange.Raise(e, null);
    void Size((int Width, int Height) size) => ((GameWindow)_game.Exchange.Resolve<IGameWindow>()).ResizeWindow(size.Width, size.Height);
    void Attach(IComponent component) => _game.Exchange.Attach(_attached = component);
    void Ask<T>(IQueryEvent<T> e) => _ = _game.Exchange.RaiseQueryA(e, null);
    IText Text(string text) => new LiteralText(text);

    public static TheoryData<string> Screens =>
    [
        "main menu", "options", "extras", "save", "picture of the menu", "new extras", "new options", "new save",
        "text", "question", "number", "quantity", "person", "word", "map number", "positions", "list", "thing",
        "backpack", "backpack 2", "backpack 3", "chest", "door", "things after a fight", "details", "fight", "talk", "menu of a place", "map", "town", "rest", "land", "in the hand"
    ];

    void Open(string screen)
    {
        switch (screen)
        {
            case "main menu": Attach(new MainMenu()); break;
            case "options": Attach(new OptionsMenu()); break;
            case "extras": Attach(new ExtrasMenu()); break;
            case "save": Attach(new PickSaveSlotMenu(true, Base.SystemText.MainMenu_SaveOnWhichPosition, 1)); break;
            case "picture of the menu": Attach(new ClassicMenuBackdrop()); break;
            case "new extras": Attach(new ModernExtrasMenu()); break;
            case "new options": Attach(new ModernOptionsMenu()); break;
            case "new save": Attach(new ModernSaveMenu(true)); break;
            case "text": Raise(new ShowMessageEvent(Base.SystemText.InvMsg_ThisIsAVitalItem)); break;
            case "question": Ask(new YesNoPromptEvent(new StringId(Base.SystemText.InvMsg_ReallyThrowThisItemAway))); break;
            case "number": Ask(new NumericPromptEvent((TextId)Base.SystemText.MsgBox_EnterNumber, 0, 9999)); break;
            case "quantity": Ask(new ItemQuantityPromptEvent(new StringId(Base.SystemText.InvMsg_TakeHowManyItems), (SpriteId)Base.ItemGfx.ItemSprites, 3, 11, false)); break;
            case "person": Ask(new PartyMemberPromptEvent(new StringId(Base.SystemText.InvMsg_ThisIsAVitalItem))); break;
            case "word": Ask(new TextPromptEvent { Title = Base.SystemText.MsgBox_EnterNumber, Value = "Tom" }); break;
            case "map number": Raise(new LoadMapPromptEvent()); break;
            case "positions": Raise(new ShowCombatPositionsDialogEvent()); break;
            case "list": Ask(new ListPromptEvent(Base.SystemText.MsgBox_EnterNumber, Enumerable.Range(0, 5).Select(x => new ListPromptOption(Text($"Line {x}"))).ToList())); break;
            case "thing": Ask(ItemPromptEvent.ForThingsOf(_game.Party.Leader.Effective.Inventory, new StringId(Base.SystemText.InvMsg_TakeHowManyItems))); break;
            case "backpack": Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); break;
            case "backpack 2": Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); Raise(new InventorySetPageEvent(InventoryPage.Stats)); break;
            case "backpack 3": Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); Raise(new InventorySetPageEvent(InventoryPage.Misc)); break;
            case "chest": _ = _game.Exchange.RaiseA((IEvent)Event.Parse("chest Chest.Unknown1_Empty Item.Pistol 0 255 255", out _), null); break;
            case "door": _ = _game.Exchange.RaiseA((IEvent)Event.Parse("door Door.HClan_HunterClanKey Item.HunterClanKey 100 255 255", out _), null); break;
            case "things after a fight":
                _ = _game.Exchange.RaiseA(new ShowBattleLootEvent([new ItemSlot(default).Set(Base.Item.Sword, 1), new ItemSlot(default).Set(Base.Item.Torch, 7)], 50, 3), null);
                break;
            case "details": Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); Raise(new InventoryExamineEvent(Base.Item.Sword) { Slot = _game.Party.Leader.Effective.Inventory.Slots[0] }); break;
            case "fight": Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)); break;
            case "talk": _ = _game.Exchange.RaiseA(new StartDialogueEvent((AssetId)(SheetId)Base.NpcSheet.Riko), null); break;
            case "menu of a place":
                Attach(new ContextMenu());
                Raise(new ContextMenuEvent(new Vector2(200, 100), Text("Somewhere"), [new ContextMenuOption(Text("Look"), new StopClockEvent(), ContextMenuGroup.Actions), new ContextMenuOption(Text("Main menu"), new StopClockEvent(), ContextMenuGroup.System)]));
                break;
            case "map": _game.Do("new_game Map.Jirinaar 45 54"); _game.Run(0.2f); _game.Do("show_automap"); break;
            case "town": _game.Do("new_game Map.Jirinaar 45 54"); _game.Do("set_special_item_active Item.Compass true"); Attach(new Compass()); break;
            case "rest": Attach(new RestingScreen()); break;
            case "land": Raise(new HoverTextEvent(Text("Something"))); Raise(new DescriptionTextEvent(Text("A description at the bottom, long enough for two lines of the status bar"))); break;
            case "in the hand": // The real pointer, with seven torches
                if (_game.Exchange.Resolve<UAlbion.Game.Input.ICursorManager>() is MockCursorManager mock)
                    mock.Remove();
                Attach(new UAlbion.Game.Veldrid.Input.CursorManager());
                Raise(new SetCursorEvent(Base.CoreGfx.Cursor));
                Raise(new SetHeldItemCursorEvent((SpriteId)Base.ItemGfx.ItemSprites, 3, 1, 7, false));
                break;
            default: throw new ArgumentOutOfRangeException(nameof(screen), screen, null);
        }

        _game.Run(0.4f);
    }

    void Close()
    {
        Raise(new SetHeldItemCursorEvent(SpriteId.None, 0, 0, 0, false));
        Raise(new ShowCursorEvent(false));
        Raise(new PrepareFrameEvent());
        Raise(new ShowCursorEvent(true));
        (_attached as Component)?.Remove();
        _attached = null;
        foreach (var window in _game.Windows.Reverse().ToList())
            ((Component)window).Remove();
        Begin();
    }

    void Begin()
    {
        V.Game.Ui.Transitions.InventoryChangLerpSeconds.Write(_game.Exchange.Resolve<UAlbion.Api.Settings.ISettings>(), 0); // The weight glides to its new value by the real clock, and the PC may be slow
        _game.Do("new_game Map.TorontoBegin 31 76");
        _game.Do("dismiss_message");
        _game.Do("add_party_member PartyMember.Drirr");
        _game.Do("dismiss_message");
        var tom = (UAlbion.Formats.Assets.Sheets.CharacterSheet)_game.State.GetSheet(Base.PartySheet.Tom);
        tom.Inventory.Slots[0].Set(Base.Item.Sword, 1);
        tom.Languages |= _game.State.GetSheet(Base.NpcSheet.Riko).Languages; // To talk with him
        Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Tom)));
        _game.Run(0.2f);
    }

    /// <summary>Everything of the interface that is drawn: where, how large, what of which picture</summary>
    List<string> Drawn()
    {
        for (int i = 0; i < 3; i++)
        {
            Raise(new PostEngineUpdateEvent());
            Raise(new LayoutEvent());
        }

        Raise(new SetCursorPositionEvent(300, 200));
        Raise(new PrepareFrameEvent());
        var window = _game.Exchange.Resolve<IGameWindow>();
        var batches = _game.Exchange.AllSubscribers
            .Concat(ConversationPlayer.Descendants((IComponent)_game.Exchange.Resolve<IBatchManager<SpriteKey, SpriteInfo>>()))
            .OfType<MockSpriteBatch<SpriteInfo>>()
            .Distinct();

        var result = new List<string>();
        foreach (var batch in batches.Where(x => (x.Key.Flags & SpriteKeyFlags.NoTransform) != 0))
            foreach (var x in batch.Instances)
                if (x.Size.X != 0 && x.Position.X < 1000)
                {
                    // In points of the interface, that is what one can compare and read
                    var place = window.NormToUi(new Vector2(x.Position.X, x.Position.Y));
                    var size = window.NormToUiRelative(new Vector2(x.Size.X, x.Size.Y));
                    result.Add(FormattableString.Invariant($"{WithoutNumber(batch.Key.Texture.Name)}: {place.X:0.0} {place.Y:0.0} {size.X:0.0} x {size.Y:0.0}"));
                }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>The menu has one of several pictures, and the dot of the compass blinks</summary>
    static string WithoutNumber(string name) => name.Contains("MenuBackground", StringComparison.Ordinal) || name.Contains("CompassDot", StringComparison.Ordinal) ? name.TrimEnd("0123456789".ToCharArray()) : name;

    /// <summary>As if it had been opened in the new size, whatever the size was before</summary>
    [GameDataTheory]
    [MemberData(nameof(Screens))]
    public void EverythingFollowsTheWindow(string screen)
    {
        Size(Sizes[0]);
        Begin();
        _game.Exchange.Attach(new MainMenuLogic()).Attach(new StatusBar()).Attach(new ClockWidget()).Attach(new MonsterEye());
        var nothingOpen = Drawn();
        Open(screen);
        Assert.True(Drawn().Except(nothingOpen).Any(), $"{screen} isn't open");
        var before = Sizes[0];
        var wrong = new List<string>();
        int most = 0;
        foreach (var size in Sizes.Skip(1))
        {
            Size(size);
            _game.Run(0.1f);
            var changed = Drawn();
            Close();
            Open(screen);
            var opened = Drawn();
            most = Math.Max(most, opened.Count);
            var stale = changed.Except(opened).Take(3).ToList();
            var missing = opened.Except(changed).Take(3).ToList();
            if (stale.Count + missing.Count > 0)
                wrong.Add($"{before.Width}x{before.Height} -> {size.Width}x{size.Height}: {string.Join(" | ", stale)} INSTEAD OF {string.Join(" | ", missing)}");
            before = size;
        }

        Assert.True(most > 0, "Nothing is drawn");
        Assert.True(wrong.Count == 0, $"{screen}, {wrong.Count} of {Sizes.Length - 1}: {string.Join("\n", wrong.Take(6))}");
    }

    /// <summary>Nothing stands out of the frame of its window, and nothing out of the screen. In all languages, their words are of different lengths</summary>
    [GameDataTheory]
    [MemberData(nameof(Screens))]
    public void NothingStandsOut(string screen)
    {
        _game.Exchange.Attach(new MainMenuLogic()).Attach(new StatusBar());
        Size((1920, 1080));
        Begin();
        var wrong = new List<string>();
        foreach (var language in _game.Exchange.Resolve<IModApplier>().AvailableLanguages)
        {
            Raise(new SetLanguageEvent(language.Id));
            Close();
            Open(screen);
            for (int i = 0; i < 3; i++) Raise(new LayoutEvent());
            var root = _game.Exchange.Resolve<ILayoutManager>().GetLayout();
            foreach (var part in root.DepthFirstSearch(x => x.Children.Count == 0 && x.Element is not (UiBlocker or NativeMenuDialog or ModernSaveMenu) && // The latter two draw everything themselves
                x.Extents.Width > 0 && x.Extents.Height > 0))
            {
                var frame = part.Ancestors.FirstOrDefault(x => x.Element is DialogFrame) ?? root;
                var (inner, outer) = (part.Extents, frame.Extents);
                if (inner.X < outer.X || inner.Y < outer.Y || inner.X + inner.Width > outer.X + outer.Width || inner.Y + inner.Height > outer.Y + outer.Height)
                    wrong.Add($"{language.Id}: {part.Element} {inner} in {frame.Ancestors.FirstOrDefault(x => x.Element is Dialog)?.Element?.GetType().Name ?? "the screen"} {outer}");
            }
        }

        Assert.True(wrong.Count == 0, $"{screen}, {wrong.Count}: {string.Join("\n", wrong.Distinct().Take(8))}");
    }
}
