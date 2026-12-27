using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Scenes;
using UAlbion.Game.Text;
using Veldrid.Sdl2;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// What the keys and the mouse stand for is put on two piles, and some modes of the keys bring one of the mouse with them (World2D, ContextMenu). Whoever takes his two off
/// in the wrong order takes that of somebody else, and the mouse is dead until another screen has been opened and closed
/// </summary>
[Collection(GameDataCollection.Name)]
public class ModeTests
{
    const string InTwoD = "Map.TorontoBegin 31 76", InThreeD = "Map.Jirinaar 45 54";

    internal static string Modes(MouseGame g) => $"{g.Input.InputMode} [{string.Join(" ", g.Input.InputModeStack)}] {g.Input.MouseMode} [{string.Join(" ", g.Input.MouseModeStack)}] active: "
        + string.Join(" ", g.Exchange.AllSubscribers.Select(x => x.GetType().Name).Where(x => x.EndsWith("MouseMode", StringComparison.Ordinal) || x.EndsWith("InputMode", StringComparison.Ordinal)).Distinct().Order());

    /// <summary>The right button on the map: a menu in 2D and in 3D</summary>
    static void AssertMouseIsAlive(MouseGame g, string what)
    {
        g.Deeds.Clear();
        g.Point((180, 90));
        g.Click(MouseButton.Right);
        g.Frames(4);
        Assert.True(g.Deeds.Count > 0 || g.IsMenuOpen, $"{what}: the mouse is dead, {Modes(g)}");
        g.Raise(new CloseWindowEvent());
        g.Frames(3);
    }

    static AlbionTask Begin(MouseGame g, IEvent e) => g.Exchange.RaiseA(e, null);
    static IEvent Read(string e) => Event.Parse(e, out var error) ?? throw new FormatException(error);
    static void Escape(MouseGame g) => g.Type(Key.Escape);

    static readonly Dictionary<string, Action<MouseGame>> Ends = new()
    {
        ["by itself"] = g => { for (int i = 0; i < 4000 && g.Input.InputMode == InputMode.Film; i++) g.Frame(); },
        ["key"] = Escape,
        ["click"] = g => g.Click(),
    };

    public static TheoryData<string, string> Ways
    {
        get
        {
            var result = new TheoryData<string, string>();
            foreach (var place in new[] { InTwoD, InThreeD })
                foreach (var end in Ends.Keys)
                    result.Add(place, end);
            return result;
        }
    }

    /// <summary>As play_anim does it, and as scripts do it that show a few pictures at a time</summary>
    [GameDataTheory]
    [MemberData(nameof(Ways))]
    public void AfterAnAnimationTheMouseIsAliveTest(string place, string end)
    {
        var g = new MouseGame(place);
        g.Point((180, 90));
        var before = Modes(g);
        foreach (var events in new[] { new[] { "play_anim 3 0 0 1 3" }, ["start_anim 3 0 0 3", "play 5"], ["play_film Video.Intro"] })
        {
            foreach (var e in events)
                Begin(g, Read(e));
            Assert.Equal((InputMode.Film, MouseMode.Film), (g.Input.InputMode, g.Input.MouseMode));
            if (events[0].Contains("film", StringComparison.Ordinal) && end == "by itself") // Minutes
                g.Raise(new SkipFilmEvent());
            else
                Ends[end](g);
            g.Raise(new ShowMapEvent());
            g.Frames(20);
            Assert.True(before == Modes(g), $"{events[0]}: {before} > {Modes(g)}");
            AssertMouseIsAlive(g, events[0]);
        }
    }

    public static TheoryData<int> Scripts => new(SkipFilmTests.Scenes().Select(x => (int)((object[])x)[0]).Distinct());

    /// <summary>
    /// All scripts with animations, each on a map that has it. Some of them end on another map, or at the end of the story. Somebody clicks all the time, also between the
    /// films, and afterwards the party doesn't walk to where he has clicked
    /// </summary>
    [GameDataTheory]
    [MemberData(nameof(Scripts))]
    public void AfterAScriptTheMouseIsAliveTest(int script)
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        if (SkipFilmTests.MapOf(assets, script) is not { } map)
            return;

        Assert.Equal(Play(map, script, false), Play(map, script, true));
    }

    static string Play(MapId map, int script, bool clicks)
    {
        var g = new MouseGame($"Map.{map.Id} 20 20");
        var task = Begin(g, new DoScriptEvent(new ScriptId(AssetType.Script, script)));
        int films = 0;
        bool isOver = false;
        g.Exchange.Attach(new AdHocComponent("end", x => x.On<ScriptEndedEvent>(_ => isOver = true)));
        for (int i = 0; i < 30 * 600 && !task.IsCompleted; i++)
        {
            if (g.Input.InputMode == InputMode.Film)
            {
                films++;
                g.Click();
            }
            else if (clicks && !isOver && i % 3 == 0)
            {
                g.Point(i % 2 == 0 ? (300, 100) : (60, 100));
                if (!isOver) // Otherwise the click would count
                    g.Click();
            }

            if (!task.IsCompleted)
                g.Frame();
            g.Raise(new DismissMessageEvent());
            g.Raise(new RespondEvent(1));
        }

        Assert.True(task.IsCompleted && films > 0, $"{films} films, {Modes(g)}");
        g.Point((180, 100));
        g.Frames(90);
        var place = g.Game.Scene switch { SceneId.World2D => InTwoD, SceneId.World3D => InThreeD, _ => null };
        if (place == null)
            return "no map any more";

        Assert.Equal(Modes(new MouseGame(place)), Modes(g));
        return $"{g.Exchange.Resolve<IMapManager>().Current.MapId} {g.Game.Party.Leader.GetPosition()}";
    }

    /// <summary>Every screen and every window, there and back. The order check of the whole program does the same with everything that is in it, but not every time</summary>
    [GameDataTheory]
    [InlineData(InTwoD)]
    [InlineData(InThreeD)]
    public void EverybodyTakesHisOwnModesAwayTest(string place)
    {
        var faults = new List<string>();
        foreach (var name in OrderAudit.TripNames.Where(x => place == InThreeD || !x.Contains("dungeon", StringComparison.Ordinal)))
        {
            var g = new MouseGame(place);
            g.Point((180, 120));
            var before = Modes(g);
            OrderAudit.Trip(g, name);
            g.Frames(3);
            g.Point((180, 120));
            for (int i = 0; i < 12; i++) { g.Raise(new DismissMessageEvent()); g.Frame(); }
            if (before != Modes(g))
                faults.Add($"{name}: {before} > {Modes(g)}");
        }

        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    /// <summary>
    /// Something comes over an animation, or the map with it goes away. That needs an event chain that runs beside it. That a screen comes and goes while an animation is still
    /// running would leave the mode of the film behind, but nothing can bring one: the map stands still, and all keys and buttons only end the animation
    /// </summary>
    [GameDataTheory]
    [InlineData(InTwoD)]
    [InlineData(InThreeD)]
    public void AnAnimationThatIsLeftTest(string place)
    {
        var over = new Dictionary<string, (Action<MouseGame> Open, Action<MouseGame> Close)>
        {
            ["backpack"] = (g => g.Raise(new InventoryOpenEvent(Base.PartyMember.Tom)), g => g.Raise(new InventoryCloseEvent())),
            ["main menu"] = (g => g.Raise(new PushSceneEvent(SceneId.MainMenu)), g => g.Raise(new PopSceneEvent())),
            ["fight"] = (g => g.Raise(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon)), g => g.Raise(new EndCombatEvent(CombatResult.Retreat))),
            ["another map, 2D"] = (g => Begin(g, Read($"teleport Map.Nakiridaani 120 120")), _ => { }),
            ["another map, 3D"] = (g => Begin(g, Read($"teleport {InThreeD}")), _ => { }),
            ["another game"] = (g => Begin(g, Read($"new_game {place}")), _ => { }),
        };

        var faults = new List<string>();
        foreach (var (name, (open, close)) in over)
        foreach (bool endsFirst in new[] { true, false })
        {
            if (!endsFirst && !name.StartsWith("another", StringComparison.Ordinal))
                continue;

            var g = new MouseGame(place);
            Begin(g, Read("play_anim 3 0 0 1 3"));
            g.Frames(3);
            Assert.True(g.Exchange.Resolve<IVideoManager>().IsMapFrozen);
            open(g);
            g.Frames(3);
            if (endsFirst) { g.Raise(new SkipFilmEvent()); g.Frames(3); close(g); }
            else { close(g); g.Frames(3); g.Raise(new SkipFilmEvent()); }
            for (int i = 0; i < 20; i++) { g.Raise(new DismissMessageEvent()); g.Frame(); }
            var expected = Modes(new MouseGame(g.Game.Scene == SceneId.World3D ? InThreeD : InTwoD));
            if (expected != Modes(g))
                faults.Add($"{name}, {(endsFirst ? "the animation ends first" : "closed first")}: {Modes(g)} instead of {expected}");
        }

        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }
}
