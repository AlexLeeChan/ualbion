using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// What happens when the party arrives somewhere: on real maps, with the scripts of the game and all their walking and
/// films. The player only closes the texts.
/// </summary>
[Collection(GameDataCollection.Name)]
public class ArrivalTests
{
    sealed class Watcher : Component
    {
        public List<string> Chains { get; } = [];
        public List<string> Films { get; } = [];
        public List<SceneId> Scenes { get; } = [];
        public List<ScriptId> Scripts { get; } = [];
        public Watcher()
        {
            On<DoScriptEvent>(e => Scripts.Add(e.ScriptId));
            On<TriggerChainEvent>(e =>
            {
                if (e.Source.Trigger == TriggerType.Normal)
                    Chains.Add($"{e.Source.AssetId} {e.Source.X},{e.Source.Y}");
            });
            On<PlayAnimationEvent>(e => Films.Add(e.VideoId.ToString()));
            On<StartAnimEvent>(e => Films.Add(e.ToString()));
            On<PushSceneEvent>(e => Scenes.Add(e.SceneId));
        }
    }

    readonly HeadlessGame _game;
    readonly Watcher _watcher = new();

    public ArrivalTests()
    {
        if (GameDataFactAttribute.Reason != null)
            return;

        _game = new HeadlessGame(true);
        Do("new_game Map.TorontoBegin 31 76");
        _game.Run(1);
        _game.Exchange.Attach(_watcher);
    }

    void Do(string text) => _game.Exchange.Raise(Event.Parse(text, out var error) ?? throw new FormatException(error), null);

    /// <summary>Let the time pass and close every text, until something has happened</summary>
    bool PlayUntil(Func<bool> isDone, float seconds)
    {
        for (float t = 0; t < seconds && !isDone(); t += 0.5f)
        {
            _game.Run(0.5f);
            Do("dismiss_message");
        }

        return isDone();
    }

    MapId Map => _game.Exchange.Resolve<IMapManager>().Current.MapId;
    (int X, int Y) Position
    {
        get
        {
            var position = _game.Party.Leader.GetPosition();
            return ((int)position.X, (int)(_game.Exchange.Resolve<IMapManager>().Current.MapType == MapType.ThreeD ? position.Z : position.Y));
        }
    }

    void Go(MapId map, int x, int y)
    {
        Do($"teleport {map} {x} {y} North 255 0");
        PlayUntil(() => false, 2);
        _watcher.Chains.Clear();
    }

    [GameDataFact]
    public void TheReturnToTheTorontoTest()
    {
        // The party arrives on a solid square, and a script leads it to the next map
        Go(Base.Map.Umajo4, 105, 125);
        Do("teleport Map.TorontoDiscovery 35 55 North 255 0");
        Assert.Equal((MapId)Base.Map.TorontoDiscovery, Map);
        Assert.Contains("Map.TorontoDiscovery 35,55", _watcher.Chains);
        Assert.True(PlayUntil(() => Position == (35, 52), 20), $"Nobody leaves the square, {Position}");
        Assert.True(PlayUntil(() => Map == Base.Map.TorontoDiscoveryWithJoe, 120), $"Still at {Map} {Position}");
        Assert.Contains("Map.TorontoDiscoveryWithJoe 22,9", _watcher.Chains); // And there it goes on
    }

    [GameDataFact]
    public void ThePlayerLeavesASolidSquareTest()
    {
        // Seen in the original: from the edge of the water into the desert, where the sand divers wait. Not into the water
        Go(Base.Map.Umajo, 143, 182);
        Walk(-1, 0);
        Assert.Equal((143, 182), Position);
        Walk(0, 1);
        Assert.Equal(["Map.Umajo 143,183"], _watcher.Chains);
        Assert.Equal(SceneId.Combat, _game.Scene);
    }

    [GameDataFact]
    public void NobodyWalksAroundTheExitsTest()
    {
        // There are gaps in the row of exits at the border, but the world ends there all the same
        Go(Base.Map.GratogelSouth, 203, 1);
        Walk(0, -1);
        Assert.Equal(((MapId)Base.Map.GratogelSouth, (203, 1)), (Map, Position));

        Go(Base.Map.Maini4, 1, 46);
        Walk(-1, 0);
        Assert.Equal(((MapId)Base.Map.Maini4, (1, 46)), (Map, Position));
    }

    void Walk(int x, int y)
    {
        for (int i = 0; i < 30 && _game.Scene != SceneId.Combat; i++)
        {
            Do($"party_move {x} {y}");
            _game.Run(1 / 30.0f);
        }
    }

    [GameDataFact]
    public void ASquareIsTriggeredOnceTest()
    {
        // On the same map, with and without its name, and on another one. (The tests can't build the 3D maps.)
        Go(Base.Map.TorontoBegin, 31, 76);
        BeginStep();
        Do("teleport Map.TorontoBegin 212 8 Unchanged 255 0");
        _game.Run(0.2f);
        Assert.Equal(["Map.TorontoBegin 212,8", "Map.TorontoBegin 213,8"], _watcher.Chains); // One for each foot

        Go(Base.Map.TorontoBegin, 31, 76);
        BeginStep();
        Do("teleport None 212 8 Unchanged 255 0");
        _game.Run(0.2f);
        Assert.Equal(["Map.TorontoBegin 212,8", "Map.TorontoBegin 213,8"], _watcher.Chains); // One for each foot
        Assert.Equal(((MapId)Base.Map.TorontoBegin, (212, 8)), (Map, Position));

        Go(Base.Map.Umajo, 100, 60);
        BeginStep();
        Do("teleport Map.TorontoBegin 212 8 Unchanged 255 0");
        _game.Run(0.2f);
        Assert.Equal(["Map.TorontoBegin 212,8", "Map.TorontoBegin 213,8"], _watcher.Chains); // One for each foot
    }

    // With every step of 75 seconds it happens again. That is not what the test is about
    void BeginStep() => _game.Do(new SetTimeEvent { Time = _game.State.Time.Date.AddDays(1).AddHours(8) });

    [GameDataFact]
    public void ALotOfTheStoryBeginsWithAnArrivalTest()
    {
        foreach (var (goal, script) in new (string, Base.Script)[]
        {
            ("Map.HunterClan 72 34", Base.Script.AwakenOnAlbion_111),
            ("Map.ArjanoHut 17 20", Base.Script.ArjanoEntry_140),
            ("Map.BerosRoom 12 18", Base.Script.BerosSanctuary_149),
            ("Map.CantosHouse 76 20", Base.Script.MeetingAtCantos_322)
        })
        {
            Go(Base.Map.TorontoBegin, 31, 76);
            _watcher.Scripts.Clear();
            Do($"teleport {goal} Unchanged 255 0");
            Assert.True(PlayUntil(() => _watcher.Scripts.Contains(script), 20), $"{goal}: {string.Join(", ", _watcher.Scripts)}");
        }
    }

    [GameDataFact]
    public void TheGoalDependsOnThePlaceTest()
    {
        Go(Base.Map.Umajo2, 100, 50);
        Do("teleport Map.Umajo3 159 0 Unchanged 255 0"); // 0 = keep
        Assert.Equal(((MapId)Base.Map.Umajo3, (159, 50)), (Map, Position));

        Go(Base.Map.Umajo2, 100, 50);
        Do("teleport Map.Umajo3 246 20 Unchanged 255 8"); // 10 to the left
        Assert.Equal(((MapId)Base.Map.Umajo3, (90, 20)), (Map, Position));

        Go(Base.Map.Umajo2, 100, 50);
        Do("teleport Map.Umajo3 20 5 Unchanged 255 9");
        Assert.Equal((20, 55), Position);

        Go(Base.Map.Umajo2, 100, 50);
        Do("teleport None 1 255 Unchanged 255 10");
        Assert.Equal(((MapId)Base.Map.Umajo2, (101, 49)), (Map, Position));
    }

    [GameDataFact]
    public void TheEndOfTheGameTest()
    {
        // The last enemy gives up. Everything that follows is in the data
        Go(Base.Map.TorontoReactorWithAI, 30, 30);
        foreach (var name in new[] { "Drirr", "Sira" })
            Do($"add_party_member PartyMember.{name}");
        _watcher.Films.Clear();
        _watcher.Scenes.Clear();
        var chain = _game.Exchange.Resolve<IMapManager>().Current.MapData;
        _game.Exchange.Raise(new TriggerChainEvent(chain, 41, new EventSource(Map, TriggerType.Action)), null);
        _game.Run(1);
        Assert.Equal(SceneId.Combat, _game.Scene);

        Do("end_combat Surrender");
        _game.Run(1);
        Assert.DoesNotContain(SceneId.MainMenu, _watcher.Scenes);
        Assert.True(PlayUntil(() => Map == Base.Map.Endgame, 120), $"Still at {Map} {Position}, {string.Join(", ", _watcher.Films)}");
        Assert.DoesNotContain(SceneId.MainMenu, _watcher.Scenes);
        Assert.True(PlayUntil(() => _game.Scene == SceneId.MainMenu, 300), $"Still at {Map} {Position}, {string.Join(", ", _watcher.Films)}");
        Assert.Equal(
            ["Video.ThrowingSeed", "Video.CpuGoBoom", "start_anim 16 0 0 3", "start_anim 17 0 0 1 3", "Video.Endgame3", "start_anim 19 0 0 3"],
            _watcher.Films);
    }
}
