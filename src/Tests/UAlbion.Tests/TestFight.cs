using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Inventory;
using UAlbion.Game.State;

namespace UAlbion.Tests;

/// <summary>
/// Random numbers that a test decides. Unless it says otherwise nothing breaks, everybody rolls 50 out of 100, and
/// damage and protection count fully.
/// </summary>
sealed class Dice : ServiceComponent<IRandom>, IRandom
{
    public Queue<int> Percent { get; } = [];
    public Queue<int> Tactics { get; } = []; // Of the monsters: 0-5 magic, 6 and 7 close range, 8-13 long range
    public int Break { get; set; } = 999;
    public int Variation { get; set; } = 50;
    public int Other { get; set; }
    public List<int> Asked { get; } = [];

    public int Generate(int max)
    {
        Asked.Add(max);
        return max switch
        {
            1000 => Break,
            100 => Percent.TryDequeue(out var percent) ? percent : 50,
            51 => Variation,
            16 => Tactics.TryDequeue(out var tactic) ? tactic : 6 + 2 * (Asked.Count % 2), // Close or long range
            _ => Math.Min(Other, max - 1)
        };
    }
}

/// <summary>
/// A whole fight between members of the party and monsters on the original data. Everybody can be changed before and
/// during the fight. To keep it clear, nobody has any skill, armour or things unless the test gives it to him.
/// </summary>
sealed class TestFight
{
    readonly MonsterGroup _group; // Has to stay in the cache
    readonly List<ItemData> _items = [];
    AlbionTask _fight;

    public HeadlessGame Game { get; }
    public Dice Dice { get; } = new();
    public Battle Battle { get; private set; }
    public List<IEvent> Shown { get; } = [];
    public bool IsOver => _fight.IsCompleted;

    public TestFight(params string[] others)
    {
        Game = new HeadlessGame(random: Dice);
        Game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
        foreach (var member in others)
            Game.Do("add_party_member PartyMember." + member);

        int slot = 0;
        foreach (var name in Game.Members.ToList())
        {
            Place(name, 18 + slot++);
            Change(name, x =>
            {
                foreach (var attribute in x.Attributes.Enumerate().Concat(x.Skills.Enumerate()))
                    (attribute.Current, attribute.Max, attribute.Boost) = (0, 100, 0);
                (x.Combat.LifePoints.Current, x.Combat.LifePoints.Max) = (100, 100);
                (x.Combat.BaseAttack, x.Combat.BaseDefense, x.Combat.ActionPoints) = (10, 0, 1);
                foreach (var item in x.Inventory.EnumerateAll())
                    item.Clear();
            });
        }

        Game.Exchange.Attach(new Listener(this));
        _group = Game.Assets.LoadMonsterGroup(Base.MonsterGroup.TwoSkrinn1);
    }

    sealed class Listener : Component
    {
        public Listener(TestFight fight)
        {
            On<CombatHitEvent>(fight.Shown.Add);
            On<CombatWalkEvent>(fight.Shown.Add);
            On<CombatFleeEvent>(fight.Shown.Add);
            On<CombatShotEvent>(fight.Shown.Add);
            On<CombatBlowEvent>(fight.Shown.Add);
            On<CombatAnimationEvent>(fight.Shown.Add);
            On<CombatSquaresEvent>(fight.Shown.Add);
            On<CombatDestroyedEvent>(fight.Shown.Add);
            On<CombatBlinkEvent>(fight.Shown.Add);
            On<LifePointsChangedEvent>(fight.Shown.Add);
            On<EndCombatEvent>(fight.Shown.Add);
        }
    }

    // ------------------------------------------------------------------ before the fight

    static SheetId Id(string name) => Enum.Parse<Base.PartySheet>(name);
    public CharacterSheet Sheet(string name) => (CharacterSheet)Game.State.GetSheet(Id(name));
    public PlayerConditions Conditions(string name) => Sheet(name).Combat.Conditions;
    public int LifePoints(string name) => Sheet(name).Combat.LifePoints.Current;

    /// <param name="name">Name of the member</param>
    /// <param name="tile">18 to 29</param>
    public void Place(string name, int tile)
        => Game.Exchange.Raise(new SetPlayerCombatSlotEvent(new PartyMemberId(Config.AssetType.PartyMember, Id(name).Id), tile - 18), null);

    public void Change(string name, Action<CharacterSheet> change)
    {
        change(Sheet(name));
        Game.Exchange.Raise(new InventoryChangedEvent(new InventoryId(Id(name))), null);
    }

    public void Set(PlayerCondition condition, params string[] names)
    {
        foreach (var name in names)
            Change(name, x => x.Combat.Conditions |= condition.ToFlag());
    }

    /// <summary>Change the data of an item for this test only</summary>
    public ItemData Item(ItemId id, Action<ItemData> change = null)
    {
        var item = Game.Assets.LoadItem(id);
        _items.Add(item);
        change?.Invoke(item);
        return item;
    }

    public void Start(params (Base.MonsterSheet Kind, int Tile)[] monsters)
    {
        Array.Fill(_group.Grid, MonsterId.None);
        foreach (var (kind, tile) in monsters)
            _group.Grid[tile] = new MonsterId(Config.AssetType.MonsterSheet, (int)kind);

        _fight = Game.Exchange.RaiseA(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon), null);
        Battle = ConversationPlayer.Descendants((Component)Game.Exchange.Resolve<ISceneManager>().ActiveScene).OfType<Battle>().Single();
        foreach (var (_, tile) in monsters)
        {
            Change(tile, x =>
            {
                foreach (var attribute in x.Attributes.Enumerate().Concat(x.Skills.Enumerate()))
                    attribute.Current = 0;
                (x.Combat.LifePoints.Current, x.Combat.LifePoints.Max) = (100, 100);
                (x.Combat.BaseAttack, x.Combat.BaseDefense, x.Combat.ActionPoints) = (10, 0, 1);
                x.Morale = 101;
                foreach (var item in x.Inventory.EnumerateAll())
                    item.Clear();
            });
        }
    }

    // ------------------------------------------------------------------ during the fight

    public Monster Monster(int tile) => Battle.GetTile(tile) as Monster;
    public int LifePoints(int tile) => Battle.GetLifePoints(Battle.GetTile(tile));

    public void Change(int tile, Action<CharacterSheet> change)
    {
        var monster = Monster(tile);
        change(monster.Sheet);
        monster.Refresh();
    }

    public CombatOrder Order(string name) => Battle.GetOrder(Member(name));
    public ICombatParticipant Member(string name) => Battle.Mobs.Single(x => x.SheetId == Id(name));
    public int TileOf(string name) => Enumerable.Range(0, CombatGrid.Size).Where(x => Battle.GetTile(x)?.SheetId == Id(name)).DefaultIfEmpty(-1).Single();

    public void Give(string name, CombatAction action, int target = -1, SpellId spell = default, ItemId item = default)
        => Game.Exchange.Raise(new QueueCombatActionEvent(Id(name), action, target, spell, item), null);

    public void Do(IEvent e) => Game.Exchange.Raise(e, null);

    /// <summary>Somebody casts a spell of a certain strength once, and then waits. It costs him nothing.</summary>
    public List<string> Cast(string name, SpellId spell, int strength, int target = -1, int destination = -1)
    {
        Change(name, x =>
        {
            (x.Magic.SpellPoints.Current, x.Magic.SpellPoints.Max) = (1000, 1000);
            x.Magic.SpellStrengths[spell] = (ushort)(strength * 100);
            x.Inventory.Slots[20].Set(Base.Item.TriifalaiSeed, 1);
        });
        Do(new QueueCombatActionEvent(Id(name), CombatAction.CastSpell, target, spell, Destination: destination));
        var texts = Round();
        Give(name, CombatAction.None);
        return texts;
    }

    /// <summary>Move on in steps of 1/20 second.</summary>
    public void Wait(int steps, Func<bool> until = null)
    {
        for (int i = 0; i < steps && until?.Invoke() != true; i++)
        {
            Do(new EngineUpdateEvent(0.05f));
            for (int frame = 0; frame < 3; frame++)
                Do(new PostEngineUpdateEvent());
        }
    }

    /// <summary>All buttons in the active scene, by their text without spaces</summary>
    public ILookup<string, Game.Gui.Controls.Button> Buttons()
    {
        Do(new LayoutEvent()); // The texts don't exist before that
        return ConversationPlayer
            .Descendants((Component)Game.Exchange.Resolve<Game.Gui.IDialogManager>())
            .OfType<Game.Gui.Controls.Button>()
            .ToLookup(x => Compress(string.Concat(ConversationPlayer.Descendants(x).OfType<Game.Gui.Text.UiTextBlock>().Select(y => y.Block.Text))));
    }

    public static string Compress(string text) => text.Replace(" ", "", StringComparison.Ordinal);

    public void Press(string text)
    {
        var button = Buttons()[Compress(text)].First();
        button.Receive(new HoverEvent(), null);
        button.Receive(new UiLeftClickEvent(), null);
        button.Receive(new UiLeftReleaseEvent(), null);
    }

    public TextDialog OpenText => Game.Windows.OfType<TextDialog>().LastOrDefault();
    public List<string> WindowTexts { get; } = [];

    /// <summary>Close the experience and all new levels</summary>
    public void CloseTexts()
    {
        while (OpenText != null)
            Do(new DismissMessageEvent());
    }

    /// <summary>Play a round to its end. Every text in a window is closed.</summary>
    public List<string> Round()
    {
        int texts = Game.Observer.Texts.Count;
        Shown.Clear();
        var round = Game.Exchange.RaiseA(new BeginCombatRoundEvent(), null);
        for (int i = 0; !round.IsCompleted; i++)
        {
            if (i > 1000)
                throw new TimeoutException("The round never ends. Last texts: " + string.Join(" | ", Texts.TakeLast(5)));

            Wait(5, () => round.IsCompleted);
            if (round.IsCompleted)
                break;
            if (OpenText != null)
                Do(new DismissMessageEvent());
            if (Game.IsAskingForLeader)
                Do(new RespondEvent(1));
        }

        if (Game.Observer.Errors.Count > 0)
            throw new InvalidOperationException(string.Join(" | ", Game.Observer.Errors));
        return Game.Observer.Texts.Skip(texts).ToList();
    }

    public List<string> Texts => Game.Observer.Texts;

    public CombatResult? Result => Shown.OfType<EndCombatEvent>().LastOrDefault()?.Result;
    public IEnumerable<int> Damages => Shown.OfType<CombatHitEvent>().Select(x => x.Amount);
    public void UseOriginalFaults() => V.User.Gameplay.OriginalFaults.Write(Game.Exchange.Resolve<ISettings>(), true);
}
