using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Scenes;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// Another game is loaded or started in the middle of everything that a script can wait for. The next game must then be
/// the same as if the program had just been started. Uses the real maps and clocks.
/// </summary>
[Collection(GameDataCollection.Name)]
public class SessionTests
{
    const int Slot = 986;
    readonly ITestOutputHelper _output;
    public SessionTests(ITestOutputHelper output) => _output = output;

    // All of them take longer than the test waits
    static readonly Dictionary<string, string[]> Steps = new()
    {
        ["film"] = ["play_anim Video.ApproachToAlbion 0 0 1 2"],
        ["animation"] = ["start_anim 2 0 0 2", "play 50", "stop_anim"],
        ["picture and animation"] = ["show_pic Picture.ScoutShip 0 0", "start_anim 2 0 0 2", "play 50"],
        ["update"] = ["update 40"],
        ["short update"] = ["update 6"], // Over soon after the next game has begun
        ["walk"] = ["party_move 1 0", "update 40"],
        ["people walk"] = ["npc_lock 1", "npc_move 1 1 0", "camera_lock", "update 40"],
        ["dialogue"] = ["start_dialogue NpcSheet.Riko"],
        ["text"] = ["text 1"],
        ["message"] = ["active_member_text 1"],
        ["yes or no"] = ["prompt_player 1"],
        ["number"] = ["prompt_player_numeric Equals 1042"],
        ["fight"] = ["encounter MonsterGroup.TwoSkrinn1 CombatBackground.Dungeon"],
        ["fight with changes in the party"] = ["encounter MonsterGroup.TwoSkrinn1 CombatBackground.Dungeon"],
        ["round of a fight"] = ["encounter MonsterGroup.TwoSkrinn1 CombatBackground.Dungeon"],
        ["new leader"] = ["change PartyMember.Tom Health SetToMinimum"],
        ["fade to black"] = ["fade_to_black"],
        ["black"] = ["fill_screen_0", "party_off", "update 40"],
        ["wipe"] = ["wipe 2"],
        ["pause"] = ["pause 200"],
        ["night"] = ["sleep_at_inn 50"], // At its first message
        ["chest"] = ["chest Chest.Unknown1_Empty Item.Pistol 0 255 255"],
        ["door"] = ["door Door.HClan_HunterClanKey Item.HunterClanKey 100 255 255"],
        ["script"] = ["do_script Script.AkiirsMurder_113"],
        ["map start"] = [], // The flight to the planet
    };

    static void Raise(HeadlessGame game, string text) => game.Exchange.Raise(Event.Parse(text, out var error) ?? throw new FormatException(error), null);

    [GameDataFact]
    public void NothingIsLeftOfThePreviousGameTest()
    {
        var problems = new List<string>();
        var path = CreateSave();
        IEvent[] begins = [new LoadGameEvent(Slot), new NewGameEvent(Base.Map.TorontoBegin, 33, 77)];
        try
        {
            foreach (var begin in begins)
            {
                var expected = new HeadlessGame(true);
                expected.Exchange.Raise(begin, null);
                expected.Run(1);
                AssertPlayable(expected);
                var expectedParts = GetParts(expected);
                Assert.Equal(1, expectedParts["SmallPlayer"] + expectedParts["LargePlayer"]); // One Tom

                foreach (var (name, step) in Steps)
                {
                    foreach (var useMenu in new[] { false, true })
                    {
                        var description = $"{name}, {begin}{(useMenu ? " from the menu" : "")}";
                        try
                        {
                            var game = Interrupt(name, step, begin, useMenu);
                            AssertPlayable(game);
                            var parts = GetParts(game);
                            var difference = parts.Keys.Concat(expectedParts.Keys).Distinct()
                                .Where(x => parts[x] != expectedParts[x])
                                .Select(x => $"{x} {expectedParts[x]} -> {parts[x]}")
                                .ToList();
                            if (difference.Count > 0)
                                problems.Add($"{description}: still there or missing: {string.Join(", ", difference)}");
                        }
                        catch (Exception ex)
                        {
                            problems.Add($"{description}: {ex.GetBaseException().Message.ReplaceLineEndings(" ")} {ex.StackTrace?.Split('\n').FirstOrDefault(x => x.Contains("UAlbion", StringComparison.Ordinal))}");
                        }
                    }
                }
            }
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".words");
        }

        foreach (var problem in problems)
            _output.WriteLine("PROBLEM " + problem);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    static string CreateSave()
    {
        var game = new HeadlessGame(true);
        var path = game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{Slot}");
        game.Exchange.Raise(new NewGameEvent(Base.Map.TorontoBegin, 33, 77), null);
        game.Run(0.1f);
        game.Exchange.Raise(new SaveGameEvent(Slot, "test"), null);
        Assert.True(File.Exists(path));
        return path;
    }

    static HeadlessGame Interrupt(string name, string[] step, IEvent begin, bool useMenu)
    {
        var game = new HeadlessGame(true);
        AlbionTask task;
        if (step.Length == 0)
        {
            task = game.Exchange.RaiseA(new NewGameEvent(Base.Map.FlightToAlbion, 20, 20), null);
        }
        else
        {
            game.Exchange.Raise(new NewGameEvent(Base.Map.JirinaarTownHall, 20, 20), null);
            ((CharacterSheet)game.State.GetSheet(Base.PartySheet.Tom)).Languages |= game.State.GetSheet(Base.NpcSheet.Riko).Languages;
            Raise(game, "add_party_member PartyMember.Drirr");
            Raise(game, "add_party_member PartyMember.Rainer");
            game.Run(0.5f);

            var nodes = step.Append("switch Set Switch.Switch500").Select((x, i) =>
            {
                var e = Event.Parse(x, out var error) ?? throw new FormatException(error);
                return e is IBranchingEvent branching ? new BranchNode((ushort)i, branching) : new EventNode((ushort)i, e);
            }).ToArray();
            for (int i = 0; i < nodes.Length - 1; i++)
            {
                nodes[i].Next = nodes[i + 1];
                if (nodes[i] is BranchNode branch)
                    branch.NextIfFalse = nodes[i + 1];
            }

            var map = game.Exchange.Resolve<IMapManager>().Current;
            task = game.Exchange.RaiseA(new TriggerChainEvent(new TestEventSet(map.MapId.ToMapText(), nodes), 0, new EventSource(map.MapId, TriggerType.Normal, 20, 20)), null);
        }

        game.Run(0.2f);
        Assert.False(task.IsCompleted, "The step doesn't wait");

        if (name == "fight with changes in the party")
        {
            Raise(game, "change PartyMember.Drirr Health SetToMinimum");
            Raise(game, "change PartyMember.Drirr Health AddAmount 5");
        }
        else if (name == "round of a fight")
        {
            game.Exchange.Raise(new UAlbion.Game.Combat.BeginCombatRoundEvent(), null);
            game.Run(0.2f);
        }

        if (useMenu)
        {
            game.Exchange.Raise(new PushSceneEvent(SceneId.MainMenu), null);
            game.Run(0.2f);
        }

        game.Exchange.Raise(begin, null);
        game.Run(6); // Until everything that was started before would be over
        Assert.False(task.IsCompleted, "The old chain has gone on");
        Assert.False(game.State.GetSwitch(Base.Switch.Switch500), "The old chain has gone on");
        return game;
    }

    static void AssertPlayable(HeadlessGame game)
    {
        Assert.True(game.Observer.Errors.Count == 0, string.Join(" | ", game.Observer.Errors));
        Assert.Equal(SceneId.World2D, game.Scene);
        Assert.Equal((MapId)Base.Map.TorontoBegin, game.State.MapId);
        Assert.Equal(["Tom"], game.Members);
        Assert.Empty(game.Windows);
        Assert.True(game.State.CanSave, "Saving isn't possible");

        Assert.True(game.Exchange.Resolve<IClock>().IsRunning, "The clock stands still");
        var time = game.State.Time;
        game.Run(0.5f);
        Assert.True(game.Exchange.Resolve<IClock>().IsRunning, "The clock has stopped");
        Assert.True(game.State.Time > time, "The time stands still");

        // The picture
        var map = game.Exchange.Resolve<IMapManager>().Current;
        Assert.Equal((MapId)Base.Map.TorontoBegin, map.MapId);
        Assert.False(game.Exchange.Resolve<IScreenFade>().IsDark, "The picture is black");
        Assert.Equal(map.MapData.PaletteId.ToUInt32(), game.Exchange.Resolve<IPaletteManager>().Day.Id);
        Assert.Contains(game.Exchange.EnumerateRecipients(typeof(SlowClockEvent)), x => x.GetType().Name == "MapRenderable2D");
    }

    // Everything that still receives events, by type
    static Counter GetParts(HeadlessGame game)
    {
        var parts = new Counter();
        foreach (var component in game.Exchange.AllSubscribers)
            parts[component.GetType().Name]++;
        return parts;
    }

    class Counter
    {
        readonly Dictionary<string, int> _counts = [];
        public IEnumerable<string> Keys => _counts.Keys;
        public int this[string key]
        {
            get => _counts.GetValueOrDefault(key);
            set => _counts[key] = value;
        }
    }
}
