using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.State;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>Do people stand where the scripts put them?</summary>
[Collection(GameDataCollection.Name)]
public class ScenePlacesTests(ITestOutputHelper output)
{
    /// <summary>
    /// Counts along with the script: whoever is locked is where he was then, plus all his steps, or where he jumps to.
    /// Stands behind the people in the queue, so it sees them after they have done what they were told.
    /// </summary>
    sealed class Listener : Component
    {
        readonly HeadlessGame _game;
        readonly Dictionary<int, (int X, int Y)> _expected = [];
        readonly MapData2D _map;
        public List<string> Wrong { get; } = [];
        public int Count { get; private set; }
        public bool IsOver { get; private set; }

        public Listener(HeadlessGame game)
        {
            _game = game;
            _map = (MapData2D)game.Exchange.Resolve<IMapManager>().Current.MapData;
            On<NpcLockEvent>(e =>
            {
                if (!_map.Npcs[e.NpcNum].IsUnused) // Some maps contain the scripts of other ones
                    _expected.TryAdd(e.NpcNum, Now(e.NpcNum));
            });
            On<NpcUnlockEvent>(e => _expected.Remove(e.NpcNum)); // Goes where he likes from now on
            On<NpcJumpEvent>(e =>
            {
                if (_expected.TryGetValue(e.NpcNum, out var old))
                    _expected[e.NpcNum] = (e.X ?? old.X, e.Y ?? old.Y);
            });
            On<NpcMoveEvent>(e =>
            {
                if (_expected.TryGetValue(e.NpcNum, out var old))
                    _expected[e.NpcNum] = (old.X + e.X, old.Y + e.Y);
            });
            On<ReleaseNpcsEvent>(_ =>
            {
                Count = _expected.Count;
                Wrong.AddRange(_expected.Where(x => Now(x.Key) != x.Value).Select(x => $"person {x.Key} is at {Now(x.Key)} instead of {x.Value}"));
                IsOver = true;
            });
        }

        (int X, int Y) Now(int npc)
        {
            var state = _game.State.Npcs[npc];
            return state.HasTarget ? (state.MoveToX, state.MoveToY) : (state.X, state.Y);
        }
    }

    /// <summary>Every script of a 2D map that leads people, on its own map. They have been walking about for a while when it begins</summary>
    [GameDataFact]
    public void PeopleAreWhereTheScriptPutsThemTest()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<Formats.IAssetManager>();
        var scenes = new List<(int Script, MapId Map)>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
        {
            if (assets.LoadMap(id) is not BaseMapData map || map.MapType == MapType.ThreeD)
                continue;

            foreach (var script in map.Events.Select(x => x.Event).OfType<DoScriptEvent>())
                if (assets.LoadScript(script.ScriptId)?.Any(x => x is NpcJumpEvent or NpcMoveEvent) == true)
                    scenes.Add((script.ScriptId.Id, id));
        }

        int people = 0;
        var wrong = new List<string>();
        foreach (var (script, map) in scenes.Distinct().OrderBy(x => x.Script))
        {
            var (game, _) = SoundTestGame.Start($"Map.{map.Id} 2 2");
            for (int i = 0; i < 40; i++) // Scenes at the start of a map come to their end first
            {
                game.Exchange.Raise(new DismissMessageEvent(), null);
                game.Run(0.05f);
            }

            var listener = new Listener(game);
            game.Exchange.Attach(listener);
            _ = game.Exchange.RaiseA(new DoScriptEvent(new ScriptId(AssetType.Script, script)), null);
            for (float time = 0; !listener.IsOver && time < 120; time += 0.1f)
            {
                game.Run(0.09f);
                game.Exchange.Raise(new DismissMessageEvent(), null);
            }

            people += listener.Count;
            wrong.AddRange(listener.Wrong.Select(x => $"script {script} map {map.Id}: {x}"));
            if (!listener.IsOver)
                output.WriteLine($"script {script} map {map.Id} leads elsewhere");
        }

        output.WriteLine($"{people} people");
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {people}\n{string.Join('\n', wrong)}");
        Assert.True(people > 50);
    }
}
