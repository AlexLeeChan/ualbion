using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// The desert of Umajo without Porenoil: at every tenth hour 8 times in 100 all six become unconscious. The original was watched doing it:
/// the clock goes on, they walk and rest as always, a rest wakes them, and after 48 hours they wake up by themselves. The leader isn't asked for and the game isn't over.
/// </summary>
[Collection(GameDataCollection.Name)]
public class DesertTests
{
    /// <summary>The first of a hundred comes true at every chance, the last one never does</summary>
    sealed class Luck : ServiceComponent<IRandom>, IRandom
    {
        public bool IsBad { get; set; } = true;
        public int Generate(int max) => max == 100 ? IsBad ? 0 : 99 : max / 2;
    }

    readonly Luck _luck = new();
    HeadlessGame _game;

    void Begin(Base.Map map, int life = 50, int food = 90)
    {
        _game = new HeadlessGame(true, _luck);
        _game.Do("new_game Map.TorontoBegin 31 76");
        foreach (var name in new[] { "Drirr", "Sira", "Mellthas", "Harriet", "Khunag" })
            _game.Do("add_party_member PartyMember." + name);
        _game.Do($"teleport Map.{map} 100 100 South");
        _game.Run(0.5f);
        for (int i = 0; i < 96; i++)
            _game.Do($"modify_npc_off Set {i}");
        foreach (var sheet in Sheets)
        {
            (sheet.Combat.LifePoints.Max, sheet.Combat.LifePoints.Current, sheet.Combat.Conditions) = (100, (ushort)life, 0);
            sheet.Inventory.Rations.Item = AssetId.Rations;
            sheet.Inventory.Rations.Amount = (ushort)food;
            _game.Exchange.Raise(new InventoryChangedEvent(new InventoryId(sheet.Id)), null);
        }

        _game.Do("switch Clear Switch.Switch223"); // Nobody remembers the oil
        _game.Do("ticker Ticker.Ticker208 SetAmount 9");
        _game.Do("ticker Ticker.Ticker209 SetAmount 0");
    }

    IEnumerable<CharacterSheet> Sheets => _game.Party.StatusBarOrder.Select(x => (CharacterSheet)_game.State.GetSheet(x.Id.ToSheet())).ToList();
    int Ticker(int number) => _game.State.GetTicker(new TickerId(AssetType.Ticker, number));
    int Down => Sheets.Count(x => (x.Combat.Conditions & PlayerConditions.Unconscious) != 0);
    int Drawn => _game.Exchange.AllSubscribers.Count(x => x is SmallPlayer or LargePlayer);

    void Hour()
    {
        int hour = _game.State.Time.Hour;
        _game.Do(new SetTimeEvent { Time = _game.State.Time.Date.AddHours(hour).AddMinutes(58) });
        for (int i = 0; i < 400 && (_game.State.Time.Hour == hour || _game.State.Time.Minute < 2); i++)
        {
            _game.Run(0.05f);
            _game.Exchange.Raise(new DismissMessageEvent(), null);
        }

        Assert.NotEqual(hour, _game.State.Time.Hour);
    }

    [GameDataTheory]
    [InlineData(Base.Map.Umajo)]
    [InlineData(Base.Map.Umajo2)]
    [InlineData(Base.Map.Umajo3)]
    public void TheyGetUpAfterTwoDays(Base.Map map)
    {
        Begin(map);
        Hour();
        Assert.Equal((6, 0, 47), (Down, Ticker(208), Ticker(209)));
        Assert.All(Sheets, x => Assert.Equal(50, x.Combat.LifePoints.Current));
        Assert.Equal(6, Drawn); // Nobody has disappeared

        _luck.IsBad = false;
        for (int hours = 46; hours >= 0; hours--)
        {
            if (Ticker(208) == 9)
                _game.Do("ticker Ticker.Ticker208 SetAmount 1"); // Otherwise their life goes down as well, see below
            Hour();
            Assert.False(_game.Observer.IsGameOver);
            Assert.Equal((hours == 0 ? 0 : 6, hours), (Down, Ticker(209)));
        }

        Assert.DoesNotContain(_game.Observer.Seen, x => x is PartyMemberPromptEvent);
        Assert.Equal((map, 6), ((Base.Map)_game.State.MapId.Id, Drawn));
    }

    /// <summary>In the original from 5:33 to 13:33 and 46 to 38 hours, and the ten hours begin anew. Everybody had half of his life, and a night gives half of it back</summary>
    [GameDataTheory]
    [InlineData(30)]
    [InlineData(100)] // Nothing to gain, but they wake up
    public void TheyCanRest(int life)
    {
        Begin(Base.Map.Umajo3, life);
        Hour();
        for (int i = 0; i < 3; i++) // Before that nobody is tired
            Hour();
        _game.Do("ticker Ticker.Ticker208 SetAmount 1");
        _game.Do("ticker Ticker.Ticker209 SetAmount 46");
        Assert.Equal(6, Down);
        var before = _game.State.Time;

        var task = _game.Exchange.RaiseA(new RestEvent(), null);
        for (int i = 0; i < 100 && !task.IsCompleted; i++)
        {
            _game.Exchange.Raise(new RespondEvent(1), null);
            _game.Exchange.Raise(new DismissMessageEvent(), null);
            _game.Run(0.2f);
        }

        Assert.True(task.IsCompleted);
        Assert.Equal((0, 0, 38), (Down, Ticker(208), Ticker(209)));
        Assert.Equal(8, (int)Math.Round((_game.State.Time - before).TotalHours));
        Assert.All(Sheets, x => Assert.True(x.Combat.LifePoints.Current >= 80));
        Assert.False(_game.Observer.IsGameOver);
    }

    /// <summary>The other 92 in 100 cost everybody 15 % of all his life points. That wakes nobody, and nobody asks for a leader</summary>
    [GameDataFact]
    public void LosingLifeWakesNobody()
    {
        Begin(Base.Map.Umajo3);
        Hour();
        _luck.IsBad = false;
        _game.Do("ticker Ticker.Ticker208 SetAmount 9");
        Hour();
        Assert.Equal((6, 0, 47), (Down, Ticker(208), Ticker(209)));
        Assert.All(Sheets, x => Assert.Equal(35, x.Combat.LifePoints.Current));
        Assert.False(_game.Observer.IsGameOver);

        _game.Do("change Target.Everyone MaxHealth AddAmount 1");
        Assert.Equal(6, Down);
        _game.Do("change PartyMember.Sira Health AddAmount 1");
        Assert.Equal(5, Down);
        Assert.DoesNotContain(_game.Observer.Seen, x => x is PartyMemberPromptEvent);

        // With the last life points it is the end all the same
        _game.Do("change Target.Everyone Health SetToMinimum 0");
        Assert.True(_game.Observer.IsGameOver);
    }

    /// <summary>A game that was saved meanwhile: only the leader can be seen until the others wake up</summary>
    [GameDataFact]
    public void SavedGame()
    {
        Begin(Base.Map.Umajo3);
        Hour();
        _game.Do($"save_game {PartyRulesTests.SaveSlot} test");
        _game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
        _game.Exchange.FlushQueuedEvents();
        _game.Run(0.5f);
        Assert.Equal((6, 47, 1), (Down, Ticker(209), Drawn));
        _game.Do("ticker Ticker.Ticker209 SetAmount 1");
        _luck.IsBad = false;
        Hour();
        Assert.Equal((0, 0, 6, false), (Down, Ticker(209), Drawn, _game.Observer.IsGameOver));
    }

    /// <summary>Nobody can stand up to a monster. As in the original the fight is lost as soon as the first round begins</summary>
    [GameDataFact]
    public void Fight()
    {
        Begin(Base.Map.Umajo3);
        Hour();
        _ = _game.Exchange.RaiseA(new EncounterEvent(new MonsterGroupId(AssetType.MonsterGroup, 9), CombatBackgroundId.None), null);
        for (int i = 0; i < 200 && !_game.Observer.IsGameOver; i++)
        {
            _game.Run(0.1f);
            _game.Exchange.Raise(new DismissMessageEvent(), null);
            _game.Exchange.Raise(new BeginCombatRoundEvent(), null);
        }

        Assert.True(_game.Observer.IsGameOver);
    }

    /// <summary>The events that name "unconscious" and have the number of another condition beside it, which the original never reads</summary>
    [GameDataFact]
    public void SeventeenEvents()
    {
        var game = new HeadlessGame();
        var assets = game.Exchange.Resolve<IAssetManager>();
        var sets = AssetMapping.Global.EnumerateAssetsOfType(AssetType.EventSet).Select(x => (Id: x, Set: (IEventSet)assets.LoadEventSet(x)))
            .Concat(AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (Id: x, Set: (IEventSet)assets.LoadMap(x))));
        var found = new List<string>();
        foreach ((AssetId id, IEventSet set) in sets.Where(x => x.Set?.Events != null))
            foreach (var node in set.Events)
                if (node.Event is ChangeStatusEvent { Status: PlayerCondition.Unconscious, Amount: > 0 } e)
                    found.Add($"{id}:{node.Id} {e.Target} {e.Operation} {e.Amount}");

        Assert.True(found.Count == 17, string.Join("\n", found));
    }
}
