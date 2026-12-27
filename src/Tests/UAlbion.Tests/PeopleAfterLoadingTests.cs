using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Base;
using UAlbion.Config;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Core;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>Some people don't simply talk, they have events of their own on the map. These aren't in the saved game, only the number of the first one.</summary>
[Collection(GameDataCollection.Name)]
public class PeopleAfterLoadingTests(ITestOutputHelper output)
{
    static HeadlessGame Play(string start)
    {
        var game = new HeadlessGame(true);
        game.Do($"new_game {start}");
        game.Run(0.5f);
        game.Observer.Errors.Clear();
        return game;
    }

    static void Load(HeadlessGame game)
    {
        game.Exchange.Raise(new LoadGameEvent(PartyRulesTests.SaveSlot), null);
        game.Exchange.FlushQueuedEvents();
    }

    static List<TriggerChainEvent> Watch(HeadlessGame game)
    {
        var chains = new List<TriggerChainEvent>();
        game.Exchange.Attach(new AdHocComponent("chains", x => x.On<TriggerChainEvent>(e =>
        {
            if (e.Source.AssetId.Type != AssetType.Map)
                chains.Add(e);
        })));
        return chains;
    }

    static T Person<T>(HeadlessGame game, int index) where T : IComponent =>
        ConversationPlayer.Descendants((Component)game.Exchange.Resolve<IMapManager>().Current)
            .Concat(ConversationPlayer.Descendants((Component)game.Exchange.Resolve<ISceneManager>().ActiveScene))
            .OfType<T>()
            .First(x => x switch { Npc2D a => a.Number == index, Npc3D b => b.Number == index, _ => false });

    /// <summary>All of them. Whoever is away in a new game is called for it.</summary>
    [GameDataFact]
    public void EverybodyCanBeTalkedToAfterLoading()
    {
        var game = new HeadlessGame(true);
        var chains = Watch(game);
        IEvent offer = null;
        int wanted = 0;
        game.Exchange.Attach(new AdHocComponent("menus", x => x.On<ContextMenuEvent>(e =>
            offer ??= e.Options.Select(o => o.Event).FirstOrDefault(o => o is TriggerPersonEvent { Type: TriggerType.TalkTo } t && t.NpcNum == wanted))));

        var maps = new HashSet<MapId>();
        int in2D = 0, in3D = 0;
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => (MapId)x).ToList())
        {
            if (game.Assets.LoadMap(id) is not BaseMapData data)
                continue;

            var people = Enumerable.Range(0, data.Npcs.Count)
                .Where(i => !data.Npcs[i].Id.IsNone && data.Npcs[i].EventIndex != EventNode.UnusedEventId)
                .ToList();
            if (people.Count == 0)
                continue;

            game.Exchange.Raise(new NewGameEvent(id, 10, 10), null);
            game.Exchange.FlushQueuedEvents();
            foreach (var i in people)
                game.Exchange.Raise(new NpcOnEvent((byte)i), null);

            PartyRulesTests.WithSavedGame(game, () =>
            {
                foreach (var i in people)
                {
                    Load(game);
                    var npc = data.Npcs[i];
                    var where = $"{id} {i} ({npc.Id})";
                    IEvent talk;
                    if (data is MapData3D)
                    {
                        talk = Person<Npc3D>(game, i).BuildEvent(TriggerType.TalkTo);
                        in3D++;
                    }
                    else
                    {
                        // Some of them only do something when they come to the party
                        offer = null;
                        wanted = i;
                        for (int k = 0; k < data.Npcs.Count; k++) // Somebody else may stand in front of him
                            game.Exchange.Raise(k != i ? new NpcOffEvent((byte)k) : (IEvent)new NpcOnEvent((byte)k), null);
                        var person = Person<Npc2D>(game, i);
                        for (int k = 0; k < 2; k++) // On his way to the east he is already beyond his square
                            game.Exchange.Raise(new ShowMapMenuEvent(person.State.X + k, person.State.Y), null);
                        bool canTalk = (npc.Triggers & TriggerTypes.TalkTo) != 0 && npc.Type != NpcType.Prop && person.State.X != 0; // On their plan some are away at times
                        Assert.True(!canTalk || offer != null, $"{where} isn't offered to talk");
                        talk = offer ?? person.BuildInteractionEvent();
                        in2D++;
                    }

                    chains.Clear();
                    game.Observer.Errors.Clear();
                    game.Exchange.Raise(talk, null);
                    var chain = chains.First();
                    Assert.False(chain.IsMissing, where);
                    Assert.Equal((AssetId)id, chain.EventSet.Id);
                    Assert.Equal(npc.EventIndex, chain.EntryPoint);
                    Assert.True(game.Observer.Errors.Count == 0, $"{where}: {string.Join(" | ", game.Observer.Errors)}");
                    maps.Add(id);
                }
            });
        }

        output.WriteLine($"{in2D} in 2D, {in3D} in 3D, on {maps.Count} maps");
        Assert.Equal((344, 59), (in2D + in3D, maps.Count));
    }

    /// <summary>In the Hunter Clan somebody comes to the party. After loading a game he ended the program.</summary>
    [GameDataFact]
    public void WhoeverComesToThePartyTalksAfterLoading()
    {
        const int hunter = 14;
        var game = Play("Map.HunterClan 10 10");
        game.Do($"npc_on {hunter}");
        var chains = Watch(game);
        PartyRulesTests.WithSavedGame(game, () =>
        {
            Load(game);
            var npc = game.State.Npcs[hunter];
            Assert.Equal(NpcMovement.ChaseParty, npc.MovementType);
            game.Do($"party_jump {npc.X} {npc.Y}");
            game.Run(0.5f);
            Assert.Contains(chains, x => x.EntryPoint == npc.EventIndex && x.EventSet.Id == (AssetId)(MapId)Map.HunterClan);
        });
    }

    /// <summary>The child in Kenta. After loading a game she said nothing.</summary>
    [GameDataFact]
    public void TheChildInKentaTalksAfterLoading()
    {
        var game = Play("Map.UmajoKenta 24 4");
        game.Do("npc_on 1");
        var talks = new List<StartDialogueEvent>();
        game.Exchange.Attach(new AdHocComponent("talks", x => x.On<StartDialogueEvent>(talks.Add)));
        PartyRulesTests.WithSavedGame(game, () =>
        {
            talks.Clear();
            Load(game);
            for (int i = 0; i < 40 && talks.Count == 0; i++)
                game.Run(0.5f);

            Assert.NotEmpty(talks);
        });
    }

    /// <summary>The clock goes on where it was, not at the last full minute, or everybody who walks would be somewhere else. The file has places for it</summary>
    [GameDataFact]
    public void TheClockGoesOnAfterLoading()
    {
        var game = Play("Map.HunterClan 10 10");
        foreach (var time in new[] { "09:58:59", "00:00:00", "13:13:44", "23:59:59" })
        {
            game.Do(new SetTimeEvent { Time = game.State.Time.Date + TimeSpan.Parse(time, System.Globalization.CultureInfo.InvariantCulture) });
            var before = game.State.Time;
            PartyRulesTests.WithSavedGame(game, () =>
            {
                game.Do(new SetTimeEvent { Time = before.AddHours(5) });
                Load(game);
                Assert.InRange((before - game.State.Time).TotalSeconds, 0, 0.05); // 1600 parts in 75 seconds
            });
        }
    }

    /// <summary>Older saved games can have a wrong step of the day. Then the hours and minutes count</summary>
    [GameDataFact]
    public void TheMinuteCountsWhenTheStepIsWrong()
    {
        var game = Play("Map.HunterClan 10 10");
        game.Do(new SetTimeEvent { Time = game.State.Time.Date.AddHours(13).AddSeconds(44) });
        var before = game.State.Time;
        PartyRulesTests.WithSavedGame(game, () =>
        {
            var path = game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{PartyRulesTests.SaveSlot}");
            var bytes = System.IO.File.ReadAllBytes(path);
            int step = 12 + BitConverter.ToUInt16(bytes) + 0xC8;
            Assert.Equal(13 * 48, BitConverter.ToUInt16(bytes, step));
            bytes[step] += 5;
            System.IO.File.WriteAllBytes(path, bytes);
            Load(game);
            Assert.Equal(before.AddSeconds(-44), game.State.Time, TimeSpan.FromSeconds(0.1));
        });
    }

    /// <summary>What somebody does himself doesn't carry his number, only what he sets off on a square (Trigger_NPC_event_chain)</summary>
    [GameDataFact]
    public void TheirOwnEventsDoNotTellTheirNumber()
    {
        Assert.Equal(0, Play("Map.147 5 5").Exchange.Resolve<INpcBodies>().All.First(x => x.Number == 4).BuildEvent(TriggerType.Normal).Source.NpcNumber);
        var clan = Play("Map.HunterClan 10 10");
        clan.Do("npc_on 14");
        Assert.Equal(0, Person<Npc2D>(clan, 14).BuildEvent(TriggerType.Normal).Source.NpcNumber);
    }

    /// <summary>Whatever goes wrong with the events of a map or of a saved game, the program goes on</summary>
    [GameDataTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingEventsAreOnlyReported(bool withoutSet)
    {
        const int hunter = 14;
        var game = Play("Map.HunterClan 10 10");
        game.Do($"npc_on {hunter}");
        var npc = game.State.Npcs[hunter];
        if (withoutSet)
            npc.EventSet = null;
        else
            npc.EventIndex = 0xfffe;

        game.Do($"party_jump {npc.X} {npc.Y}");
        game.Observer.Errors.Clear();
        game.Run(0.5f);
        Assert.NotEmpty(game.Observer.Errors); // With every step
        Assert.All(game.Observer.Errors, x => Assert.Contains("missing event", x, StringComparison.Ordinal));
        Assert.True(game.Exchange.Resolve<IClock>().IsRunning);
        Assert.Empty(game.Exchange.Resolve<IEventManager>().Contexts);
    }
}
