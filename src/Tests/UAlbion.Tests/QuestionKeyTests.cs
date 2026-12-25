using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.Input;
using UAlbion.Game.Magic;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;
using UAlbion.Game.Veldrid.Input;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// The keys and the right button while a question waits for its answer, pressed as the player does it, with the keys of input.json. The original knows
/// no keys there. Escape means "no" or "nothing" everywhere, and never opens the main menu above the question.
/// </summary>
[Collection(GameDataCollection.Name)]
public class QuestionKeyTests
{
    readonly HeadlessGame _game = new(true);
    readonly InputManager _input = new();
    readonly List<object> _answers = [];
    int _menus;
    int _closed; // Windows behind the question, e.g. the main menu, close with that

    sealed class Watcher : Component
    {
        public Watcher(Action onMenu, Action onClose)
        {
            On<PushSceneEvent>(e => { if (e.SceneId == SceneId.MainMenu) onMenu(); });
            On<CloseWindowEvent>(_ => onClose());
        }
    }

    void Raise(IEvent e) => _game.Exchange.Raise(e, null);
    IEnumerable<QuestionDialog> Questions => _game.Windows.OfType<QuestionDialog>();

    void Begin(InputMode mode = InputMode.World3D)
    {
        Raise(new NewGameEvent(Base.Map.TorontoBegin, 33, 77));
        _game.Run(1);
        for (int i = 0; i < 5; i++)
            Raise(new DismissMessageEvent());
        _game.Exchange.Attach(_input).Attach(new InputBinder()).Attach(new Watcher(() => _menus++, () => _closed++));
        Raise(new PushInputModeEvent(mode));
        _game.Observer.Errors.Clear();
    }

    void Press(Key key)
    {
        foreach (bool down in new[] { true, false })
            Raise(new KeyboardInputEvent { KeyEvents = [new KeyEvent(0, 0, down, false, key, default, ModifierKeys.None)], InputEvents = [] });
    }

    static Key Digit(int n) => Key.Num1 + (n - 1);

    void RightClick(IDialog dialog) => dialog.Receive(new UiRightClickEvent(), null);

    // Not "async void": xunit would wait for an answer that never comes
    void Ask<T>(IQueryEvent<T> question) => _ = Wait(question);
    async AlbionTask Wait<T>(IQueryEvent<T> question) => _answers.Add(await _game.Exchange.RaiseQueryA(question, null));

    static readonly LiteralText Something = new("Something");
    static TextId AnyText => Base.SystemText.MapPopup_ReallyRest;

    void Ask(string kind)
    {
        switch (kind)
        {
            case "yes or no": Ask(new YesNoPromptEvent(AnyText)); break;
            case "how many things": Ask(new ItemQuantityPromptEvent(new StringId(AnyText), (SpriteId)Base.CoreGfx.UiGold, 0, 20, false)); break;
            case "number": Ask(new NumericPromptEvent(AnyText, 0, 23) { Start = 1 }); break;
            case "person": Ask(new PartyMemberPromptEvent(AnyText, [(PartyMemberId)Base.PartyMember.Tom])); break;
            case "list": Ask(new ListPromptEvent(AnyText, [.. Enumerable.Range(0, 9).Select(_ => new ListPromptOption(Something))])); break;
            case "thing": Ask(new ItemPromptEvent(new StringId(AnyText), [.. Enumerable.Range(0, 9).Select(_ => new ItemPromptOption(ItemSlotId.Slot0, new ItemSlot(default).Set(Base.Item.Knife, 1), TextId.None))])); break;
            case "spell":
                var spell = _game.Assets.LoadSpell(SpellId.From(Base.Spell.LightHealing));
                Ask(new SpellPromptEvent([.. Enumerable.Range(0, 9).Select(_ => new SpellChoice(spell, SpellState.Possible, 50, 3, 0))]));
                break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    static object Nothing(string kind) => kind switch
    {
        "yes or no" => false,
        "how many things" or "number" => 0,
        "person" => PartyMemberId.None,
        _ => -1
    };

    [GameDataTheory]
    [InlineData("yes or no")]
    [InlineData("how many things")]
    [InlineData("number")]
    [InlineData("person")]
    [InlineData("list")]
    [InlineData("thing")]
    [InlineData("spell")]
    public void EscapeMeansNo(string kind)
    {
        Begin();
        Ask(kind);
        Assert.Single(Questions);
        Assert.Equal(InputMode.Question, _input.InputMode);
        Press(Key.Escape);
        Assert.Empty(Questions);
        Assert.Equal([Nothing(kind)], _answers);
        Assert.Equal(InputMode.World3D, _input.InputMode);
        Assert.Equal((0, 0), (_menus, _closed));

        Press(Key.Escape);
        Assert.Equal(1, _menus); // Without a question it does what it always does
    }

    /// <summary>In the original it closes the choice of a person, a spell, a thing or an entry of a list, but not the questions with buttons</summary>
    [GameDataTheory]
    [InlineData("yes or no", false)]
    [InlineData("how many things", false)]
    [InlineData("number", false)]
    [InlineData("person", true)]
    [InlineData("list", true)]
    [InlineData("thing", true)]
    [InlineData("spell", true)]
    public void TheRightButtonAsInTheOriginal(string kind, bool closes)
    {
        Begin();
        Ask(kind);
        RightClick(Questions.Single());
        Assert.Equal(closes, !Questions.Any());
        Assert.Equal(closes ? 1 : 0, _answers.Count);
        Assert.All(_answers, x => Assert.Equal(Nothing(kind), x));
        Assert.Equal(0, _menus);
    }

    [GameDataFact]
    public void DigitsAnswerYesOrNo()
    {
        Begin();
        foreach (var (digit, answer) in new[] { (1, true), (2, false) })
        {
            _answers.Clear();
            Ask("yes or no");
            for (int other = 3; other <= 9; other++)
                Press(Digit(other));
            Assert.Empty(_answers);
            Press(Digit(digit));
            Assert.Equal([answer], _answers);
            Assert.Empty(Questions);
        }
    }

    [GameDataTheory]
    [InlineData("list")]
    [InlineData("thing")]
    [InlineData("spell")]
    public void DigitsChooseAnEntry(string kind)
    {
        Begin();
        for (int digit = 1; digit <= 9; digit++)
        {
            _answers.Clear();
            Ask(kind);
            Press(Digit(digit));
            Assert.Equal([digit - 1], _answers);
        }

        Ask("person");
        Press(Digit(2));
        Assert.Single(Questions); // Tom is alone
        Press(Digit(1));
        Assert.Equal((PartyMemberId)Base.PartyMember.Tom, _answers[^1]);
    }

    /// <summary>They choose the number, "OK" confirms it</summary>
    [GameDataTheory]
    [InlineData("how many things")]
    [InlineData("number")]
    public void DigitsChooseANumber(string kind)
    {
        Begin();
        for (int digit = 1; digit <= 9; digit++)
        {
            _answers.Clear();
            Ask(kind);
            Press(Digit(digit));
            Assert.Empty(_answers);
            Raise(new CloseWindowEvent()); // Like "OK"
            Assert.Equal([digit], _answers);
        }
    }

    /// <summary>One key, one question</summary>
    [GameDataFact]
    public void TheKeysBelongToTheQuestionOnTop()
    {
        Begin();
        foreach (var key in new[] { Key.Escape, Digit(2) })
        {
            _answers.Clear();
            Ask("list");
            Ask("yes or no");
            Assert.Equal(2, Questions.Count());
            Press(key);
            Assert.Equal([false], _answers);
            Assert.IsType<ListPromptDialog>(Questions.Single());
            Assert.Equal(InputMode.Question, _input.InputMode);
            Press(Key.Escape);
            Assert.Equal([false, -1], _answers);
            Assert.Equal(InputMode.World3D, _input.InputMode);
        }

        Assert.Equal(0, _menus);
    }

    /// <summary>Somebody has to lead the party, so there is no way out</summary>
    [GameDataFact]
    public void EscapeDoesNotLeaveThePartyWithoutLeader()
    {
        Begin();
        Ask(new PartyMemberPromptEvent(AnyText, [(PartyMemberId)Base.PartyMember.Tom]) { IsMandatory = true });
        Press(Key.Escape);
        RightClick(Questions.Single());
        Assert.Empty(_answers);
        Assert.Equal(0, _menus);
        Press(Digit(1));
        Assert.Equal([(PartyMemberId)Base.PartyMember.Tom], _answers);
    }

    /// <summary>
    /// The loot of a fight is still there after a look at the things of the party, which is the usual way to make room. The screen that came back took
    /// the keys away from it, and Escape opened the main menu above it
    /// </summary>
    [GameDataFact]
    public void TheLootKeepsItsKeysAfterTheCharacterScreen()
    {
        Begin();
        Raise(new PushSceneEvent(SceneId.Combat));
        var done = _game.Exchange.RaiseA(new ShowBattleLootEvent([new ItemSlot(default).Set(Base.Item.Knife, 1)], 0, 0), null);
        for (int i = 0; i < 2; i++)
        {
            Raise(new InventoryOpenEvent(Base.PartyMember.Tom)); // The button "character screen"
            Assert.Equal((SceneId.Inventory, InputMode.Inventory), (_game.Scene, _input.InputMode));
            Press(Key.Escape);
            Assert.Equal((SceneId.Combat, InputMode.Question), (_game.Scene, _input.InputMode));
        }

        Press(Key.Escape);
        Assert.Equal((0, SceneId.Combat), (_menus, _game.Scene));
        Assert.IsType<YesNoMessageBox>(Questions.MaxBy(x => x.Depth));
        Press(Digit(1));
        Assert.True(done.IsCompleted);
        Assert.Equal(InputMode.Combat, _input.InputMode);
        Raise(new PopSceneEvent());
        Assert.Equal(InputMode.World2D, _input.InputMode);
    }

    /// <summary>Every window with keys of its own, in every screen that can come back after another one</summary>
    [GameDataTheory]
    [InlineData(SceneId.World2D)]
    [InlineData(SceneId.World3D)]
    [InlineData(SceneId.Combat)]
    [InlineData(SceneId.Inventory)]
    [InlineData(SceneId.Automap)]
    public void WindowsKeepTheirKeysAfterAnotherScreen(SceneId screen)
    {
        Begin(InputMode.World2D);
        if (screen != SceneId.World2D)
            Raise(new PushSceneEvent(screen));
        var mode = _input.InputMode;
        var other = screen == SceneId.Inventory ? SceneId.Combat : SceneId.Inventory;
        foreach (var kind in new[] { "yes or no", "how many things", "number", "person", "list", "thing", "spell", "map", "text", "loot" })
        {
            _answers.Clear();
            switch (kind)
            {
                case "map": Raise(new LoadMapPromptEvent()); break;
                case "text": Ask(new TextPromptEvent()); break;
                case "loot": _ = _game.Exchange.RaiseA(new ShowBattleLootEvent([], 0, 0), null); break;
                default: Ask(kind); break;
            }

            var own = kind == "text" ? InputMode.TextEntry : InputMode.Question;
            Assert.Equal(own, _input.InputMode);
            Raise(new PushSceneEvent(other));
            Assert.NotEqual(own, _input.InputMode);
            Raise(new PopSceneEvent());
            Assert.True(own == _input.InputMode, $"{kind} on {screen}: {_input.InputMode}");
            if (kind == "text")
                Raise(new TextEntryAbortEvent()); // It reads the keyboard itself
            else
                Press(Key.Escape);
            Assert.False(_game.Windows.OfType<ModalDialog>().Any(), $"{kind} on {screen}");
            Assert.Equal((mode, screen, 0), (_input.InputMode, _game.Scene, _menus));
        }
    }

    /// <summary>
    /// The questions of the maps and conversations, and the only one for a number. "No" is an answer for good in some of them, and on map 167 the
    /// answers are two kinds of weapons. So the player has to choose, Escape does nothing at all
    /// </summary>
    [GameDataTheory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void EscapeAnswersNoQuestionOfTheStory(int digit, bool answer)
    {
        Begin();
        var training = _game.Assets.LoadMap(new MapId(167)) as UAlbion.Formats.Assets.Maps.BaseMapData;
        var asked = training.Events.Select(x => x.Event).OfType<PromptPlayerEvent>().ToList();
        Assert.NotEmpty(asked);
        foreach (var (question, box) in asked.Select(x => ((QueryEvent)x, typeof(YesNoMessageBox))).Append((new PromptPlayerNumericEvent(QueryOperation.Equals, (ushort)digit), typeof(NumericPromptDialog))))
        {
            var yes = new EventNode(1, new NpcOffEvent(5));
            var set = new TestEventSet(new MapId(167).ToMapText(), new BranchNode(0, question) { Next = yes }, yes) { Id = new MapId(167) };
            Raise(new NpcOnEvent(5));
            var chain = _game.Exchange.RaiseA(new TriggerChainEvent(set, 0, new EventSource(new MapId(167), UAlbion.Formats.Assets.Maps.TriggerType.Normal)), null);
            for (int i = 0; i < 3; i++)
                Press(Key.Escape);
            Assert.IsType(box, Questions.Single());
            Assert.False(chain.IsCompleted);
            Assert.Equal((InputMode.Question, 0), (_input.InputMode, _menus));

            Press(Digit(digit));
            if (box == typeof(NumericPromptDialog))
                Raise(new CloseWindowEvent()); // "OK"
            Assert.Empty(Questions);
            Assert.True(chain.IsCompleted);
            Assert.Equal(answer || box == typeof(NumericPromptDialog), _game.State.IsNpcDisabled(MapId.None, 5));
        }
    }

    /// <summary>"Really rest?" and "wait how many hours?" from the menu of the map</summary>
    [GameDataTheory]
    [InlineData("camp")]
    [InlineData("wait")]
    public void EscapeAndTheNight(string what)
    {
        Begin();
        Raise(new LoadMapEvent(Base.Map.GratogelSouth));
        _game.Run(0.2f);
        Raise(new DismissMessageEvent());
        for (byte i = 0; i < 96; i++)
            Raise(new NpcOffEvent(i));
        for (int i = 0; i < 4; i++)
            Raise(new HourElapsedEvent());
        Raise(new DismissMessageEvent());
        var start = _game.State.Time;
        Raise(what == "camp" ? new RestEvent() : new PartyWaitEvent());
        Assert.Single(Questions);
        Press(Key.Escape);
        Assert.Empty(Questions);
        Assert.Equal(start, _game.State.Time);
        Assert.Equal(0, _menus);
    }

    /// <summary>"Throw how many away?" and "really throw away?" in the things of somebody. The thing stays, and so does the character screen</summary>
    [GameDataFact]
    public void EscapeThrowsNothingAway()
    {
        Begin(InputMode.Inventory);
        var tom = new InventoryId((PartyMemberId)Base.PartyMember.Tom);
        var slot = ((CharacterSheet)_game.State.GetSheet(Base.PartySheet.Tom)).Inventory.Slots[5].Set(Base.Item.Torch, 7);
        Raise(new InventoryChangedEvent(tom));
        Raise(new InventoryOpenEvent(Base.PartyMember.Tom));
        Assert.Equal(SceneId.Inventory, _game.Scene);

        Raise(new InventoryDiscardEvent(0, 0, tom, slot.Id.Slot));
        Assert.IsType<ItemQuantityDialog>(Questions.Single());
        Press(Digit(3));
        Press(Key.Escape);
        Assert.Empty(Questions);

        Raise(new InventoryDiscardEvent(0, 0, tom, slot.Id.Slot));
        Raise(new CloseWindowEvent()); // One of them
        Assert.IsType<YesNoMessageBox>(Questions.Single());
        Press(Key.Escape);
        Assert.Empty(Questions);
        Assert.Equal(((ItemId)Base.Item.Torch, 7), (slot.Item, slot.Amount));
        Assert.Equal(SceneId.Inventory, _game.Scene);

        Raise(new InventorySwapEvent(tom, slot.Id.Slot)); // "Take how many?"
        Assert.IsType<ItemQuantityDialog>(Questions.Single());
        Press(Key.Escape);
        Assert.Equal(7, slot.Amount);
        Assert.Equal(0, _menus);
        Assert.Empty(_game.Observer.Errors);
    }

    /// <summary>What is left behind after a fight. Escape is the same as "close" there: when something is left it asks</summary>
    [GameDataFact]
    public void EscapeAndTheThingsLeftBehind()
    {
        Begin(InputMode.Combat);
        var done = _game.Exchange.RaiseA(new ShowBattleLootEvent([new ItemSlot(default).Set(Base.Item.Knife, 1)], 0, 0), null);
        Press(Key.Escape);
        Assert.IsType<YesNoMessageBox>(Questions.MaxBy(x => x.Depth));
        Press(Key.Escape); // No, don't leave it
        Assert.IsType<BattleLootDialog>(Questions.Single());
        Press(Key.Escape);
        Press(Digit(1));
        Assert.Empty(Questions);
        Assert.True(done.IsCompleted);
        Assert.Equal(0, _menus);
    }

    /// <summary>For testers: no map is loaded without a choice</summary>
    [GameDataFact]
    public void EscapeLoadsNoMap()
    {
        Begin();
        Raise(new LoadMapPromptEvent());
        Assert.Single(Questions);
        Press(Key.Escape);
        Assert.Empty(Questions);
        Assert.Equal((MapId)Base.Map.TorontoBegin, _game.Exchange.Resolve<IMapManager>().Current.MapId);
    }

    /// <summary>A line of text has keys of its own. In the original the right button ends it without a word</summary>
    [GameDataFact]
    public void TheRightButtonEndsALineOfText()
    {
        Begin();
        Ask(new TextPromptEvent { Value = "something" });
        Assert.Equal(InputMode.TextEntry, _input.InputMode);
        RightClick(_game.Windows.OfType<TextPromptDialog>().Single());
        Assert.Equal([""], _answers);
        Assert.Equal(InputMode.World3D, _input.InputMode);
    }
}
