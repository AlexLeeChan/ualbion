using System;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Core;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Combat;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Magic;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Traps, leaders, defeat, darkness, items changed by events, and what is written to a saved game.</summary>
[Collection(GameDataCollection.Name)]
public class PartyRulesTests
{
    static HeadlessGame NewGame(params string[] members) => NewGame(Base.Map.TorontoBegin, 31, 76, members);
    static HeadlessGame NewGame(Base.Map map, int x, int y, params string[] members)
    {
        var game = new HeadlessGame();
        game.Do(new NewGameEvent(map, (ushort)x, (ushort)y));
        foreach (var member in members)
            game.Do("add_party_member PartyMember." + member);
        return game;
    }

    static ICharacterSheet Sheet(HeadlessGame game, string name) => game.State.GetSheet(Enum.Parse<Base.PartySheet>(name));
    static PlayerConditions Conditions(HeadlessGame game, string name) => Sheet(game, name).Combat.Conditions;

    static void SetLuck(HeadlessGame game, int value)
    {
        foreach (var member in game.Party.StatusBarOrder)
        {
            game.Do($"change_attribute PartyMember.{((AssetId)member.Id).ToString().Split('.')[1]} Luck SetToMinimum");
            if (value > 0)
            {
                var luck = game.State.GetSheet(member.Id.ToSheet()).Attributes.Luck;
                ((CharacterAttribute)luck).Max = (ushort)value;
                ((CharacterAttribute)luck).Current = (ushort)value;
            }
        }
        game.Do("change_attribute Target.Everyone Luck AddAmount 0"); // Work it out again
    }

    // ------------------------------------------------------------------ traps

    [GameDataFact]
    public void TrapHitsTheCharacterWithTheNumberTest()
    {
        var game = NewGame("Drirr", "Sira"); // Numbers 1, 3 and 4 in the first three places
        SetLuck(game, 0);

        game.Do("trap 1 7 Member 3 0");
        Assert.Equal(PlayerConditions.None, Conditions(game, "Tom"));
        Assert.Equal(PlayerConditions.Poisoned, Conditions(game, "Drirr"));
        Assert.Equal(PlayerConditions.None, Conditions(game, "Sira")); // In the third place

        int before = Sheet(game, "Sira").Combat.LifePoints.Current;
        game.Do("trap 255 7 Member 4 6");
        Assert.InRange(before - Sheet(game, "Sira").Combat.LifePoints.Current, 3, 6);

        game.Do("trap 1 7 Member 2 0"); // Rainer isn't there
        Assert.Equal(PlayerConditions.None, Conditions(game, "Rainer"));
    }

    [GameDataFact]
    public void TrapLooksAtGenderAndTargetTest()
    {
        var game = NewGame("Drirr", "Sira");
        SetLuck(game, 0);

        game.Do("trap 1 2 Party 0 0"); // Women only
        Assert.Equal(PlayerConditions.None, Conditions(game, "Tom"));
        Assert.Equal(PlayerConditions.None, Conditions(game, "Drirr"));
        Assert.Equal(PlayerConditions.Poisoned, Conditions(game, "Sira"));

        game.Do("trap 2 7 Leader 0 0");
        Assert.Equal(PlayerConditions.Ill, Conditions(game, "Tom"));
        Assert.Equal(PlayerConditions.None, Conditions(game, "Drirr"));
    }

    [GameDataFact]
    public void LuckyOnesEscapeTheTrapTest()
    {
        var game = NewGame();
        SetLuck(game, 100);
        game.Do("trap 1 7 Leader 0 1000");
        Assert.Equal(PlayerConditions.None, Conditions(game, "Tom"));
        Assert.Contains(game.Observer.Seen, x => x is ShowMessageEvent e && e.TextId == Base.SystemText.Misc_XWasLuckyAndEscapedTheTrap);
    }

    // ------------------------------------------------------------------ points and skills

    [GameDataFact]
    public void EquipmentLiftsTheMaximumTest()
    {
        var game = NewGame();
        var sheet = (CharacterSheet)Sheet(game, "Tom");
        sheet.Inventory.RightHand.Item = Base.Item.DanusLight; // + 10
        game.Do("change PartyMember.Tom Health AddAmount 100");
        Assert.Equal(22, sheet.Combat.LifePoints.Current); // Of 12
        game.Do("change PartyMember.Tom Health SubtractAmount 1");
        Assert.Equal(21, sheet.Combat.LifePoints.Current);
    }

    [GameDataFact]
    public void NothingLearnedIsForgottenTest()
    {
        foreach (bool original in new[] { false, true })
        {
            var game = NewGame();
            game.Do($"set User.Gameplay.OriginalFaults {original}");
            game.Do("change_status PartyMember.Tom Exhausted SetToMaximum"); // 35 -> 17
            game.Do("change_skill PartyMember.Tom Melee AddAmount 5");
            Assert.Equal(22, Sheet(game, "Tom").Skills.CloseCombat.Current);
            game.Do("change_status PartyMember.Tom Exhausted SetToMinimum");
            Assert.Equal(original ? 35 : 40, Sheet(game, "Tom").Skills.CloseCombat.Current);
        }
    }

    // ------------------------------------------------------------------ sleeping

    [GameDataFact]
    public void InnkeepersDontAskForRationsTest()
    {
        var game = NewGame(Base.Map.Jirinaar, 56, 16, "Sira"); // In the spaceship the shuttle would be called for the launch meanwhile
        foreach (var (command, life, food) in new[] { ("sleep_at_inn 90", 13, 0), ("rest 8", 9, 2) }) // 1 + 10 + 2, 1 + 6 + 2
        {
            game.Do("change PartyMember.Tom Health SetAmount 1");
            game.Do("change PartyMember.Tom Food SetAmount 5");
            game.Do(command);
            Assert.Equal(Math.Min(12, life), Sheet(game, "Tom").Combat.LifePoints.Current);
            Assert.Equal(5 - food, Sheet(game, "Tom").Inventory.Rations.Amount);
            Assert.Equal(0, game.State.HoursSinceResting);
        }

        // Not even those who have none
        game.Do("change PartyMember.Sira Food SetAmount 0"); // Outside they share it
        game.Do("change PartyMember.Tom Health SetAmount 1");
        game.Do("change PartyMember.Tom Food SetAmount 1");
        game.Do("rest 8");
        Assert.Equal(1, Sheet(game, "Tom").Combat.LifePoints.Current);
        game.Do("sleep_at_inn 50");
        Assert.Equal(9, Sheet(game, "Tom").Combat.LifePoints.Current);
        Assert.Equal(1, Sheet(game, "Tom").Inventory.Rations.Amount);
    }

    [GameDataFact]
    public void IllnessWearsPeopleDownTest()
    {
        var game = NewGame("Sira");
        game.Do("change_status PartyMember.Tom Ill SetToMaximum");
        int Total(string name) => ((CharacterSheet)Sheet(game, name)).Attributes.Enumerate().Sum(x => x.Current);
        int tom = Total("Tom"), sira = Total("Sira");
        for (int i = 0; i < 10; i++)
            game.Do("sleep_at_inn 100");
        Assert.InRange(tom - Total("Tom"), 1, 10); // Some are 0 already
        Assert.Equal(sira, Total("Sira"));
    }

    // ------------------------------------------------------------------ leader and defeat

    [GameDataFact]
    public void PlayerChoosesNewLeaderTest()
    {
        var game = NewGame("Drirr", "Sira", "Mellthas");
        game.Do("change_status PartyMember.Drirr Insane SetToMaximum"); // Not fit to lead
        game.Do("change PartyMember.Tom Health SetToMinimum");

        var prompt = Assert.Single(game.Observer.Seen.OfType<PartyMemberPromptEvent>());
        Assert.True(prompt.IsMandatory);
        Assert.Equal([Base.PartyMember.Sira, Base.PartyMember.Mellthas], prompt.Members);
        Assert.Equal((PartyMemberId)Base.PartyMember.Sira, game.Party.Leader.Id); // The test picks the first one
        Assert.Equal(Base.PartySheet.Sira, game.State.Leader.Id);
        Assert.False(game.Observer.IsGameOver);
    }

    [GameDataFact]
    public void NoQuestionWhenSomeoneElseFallsTest()
    {
        var game = NewGame("Drirr");
        game.Do("change PartyMember.Drirr Health SetToMinimum");
        Assert.Empty(game.Observer.Seen.OfType<PartyMemberPromptEvent>());
        Assert.Equal((PartyMemberId)Base.PartyMember.Tom, game.Party.Leader.Id);
    }

    [GameDataFact]
    public void GameIsOverWhenEveryoneIsDownTest()
    {
        var game = NewGame("Drirr");
        game.Do("change Target.Everyone Health SetToMinimum");
        Assert.True(game.Observer.IsGameOver);
        Assert.False(game.State.Loaded);
        Assert.Equal(0, Sheet(game, "Tom").Combat.LifePoints.Current); // Nobody gets up again

        game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
        Assert.True(game.State.Loaded);
    }

    [GameDataFact]
    public void GameIsOverWhenTheTrapParalysesEveryoneTest()
    {
        var game = NewGame("Drirr");
        SetLuck(game, 0);
        game.Do("change_status Target.Everyone Paralysed SetToMaximum"); // On its own this isn't the end
        Assert.False(game.Observer.IsGameOver);
        game.Do("trap 4 7 Party 0 0");
        Assert.True(game.Observer.IsGameOver);
    }

    // Start a fight by way of an event chain that writes a text when it's over, without ending the fight
    static AlbionTask StartFight(HeadlessGame game)
    {
        var fight = new EventNode(0, Event.Parse("encounter MonsterGroup.TwoSkrinn1 CombatBackground.Dungeon", out _));
        var won = new EventNode(2, new TextEvent(1, TextLocation.NoPortrait, SheetId.None));
        var lost = new EventNode(3, new TextEvent(2, TextLocation.NoPortrait, SheetId.None));
        var result = new BranchNode(1, new QueryPreviousActionResultEvent(QueryOperation.NonZero, 0, 0)) { Next = won, NextIfFalse = lost };
        fight.Next = result;
        var set = new TestEventSet(((MapId)game.Maps.Current.MapId).ToMapText(), fight, result, won, lost);

        game.Observer.Texts.Clear();
        var task = game.Exchange.RaiseA(new TriggerChainEvent(set, 0, new EventSource(game.Maps.Current.MapId, TriggerType.Normal)), null);
        Assert.Equal(SceneId.Combat, game.Exchange.Resolve<ISceneManager>().ActiveSceneId);
        Assert.False(task.IsCompleted);
        Assert.Empty(game.Observer.Texts);
        return task;
    }

    static void EndFight(HeadlessGame game, CombatResult result) => game.Exchange.Raise(new EndCombatEvent(result), null);

    [GameDataFact]
    public void ChainWaitsForTheEndOfTheFightTest()
    {
        CheckChain(NewGame("Drirr"), CombatResult.Victory, "text 1");
        CheckChain(NewGame("Drirr"), CombatResult.Retreat, "text 2");
    }

    static void CheckChain(HeadlessGame game, CombatResult result, string expected)
    {
        var task = StartFight(game);
        EndFight(game, result);
        game.Finish(() => task.IsCompleted, "fight");
        Assert.Contains(expected, Assert.Single(game.Observer.Texts));
        Assert.False(game.IsAskingForLeader);
        Assert.NotEqual(SceneId.Combat, game.Exchange.Resolve<ISceneManager>().ActiveSceneId);
    }

    [GameDataFact]
    public void EverythingWaitsForTheNewLeaderAfterAFightTest()
    {
        var game = NewGame("Drirr");
        game.Exchange.Raise(StartClockEvent.Instance, null);
        var clock = game.Exchange.Resolve<IClock>();
        var task = StartFight(game);
        game.Exchange.Raise(Event.Parse("change_status PartyMember.Tom Insane SetToMaximum", out _), null);
        Assert.False(game.IsAskingForLeader); // Not in the middle of a turn

        EndFight(game, CombatResult.Victory);
        Assert.True(game.IsAskingForLeader);
        Assert.False(task.IsCompleted);
        Assert.False(clock.IsRunning);
        Assert.Empty(game.Observer.Texts);

        game.Exchange.Raise(new RespondEvent(1), null);
        Assert.Equal((PartyMemberId)Base.PartyMember.Drirr, game.Party.Leader.Id);
        game.Finish(() => task.IsCompleted, "fight");
        Assert.True(clock.IsRunning);
        Assert.Contains("text 1", Assert.Single(game.Observer.Texts));
    }

    [GameDataFact]
    public void TheRoundWaitsForTheNewLeaderTest()
    {
        var game = NewGame("Drirr");
        var task = StartFight(game);
        game.Exchange.Raise(Event.Parse("change PartyMember.Tom Health SetToMinimum", out _), null);
        var round = game.Exchange.RaiseA(new BeginCombatRoundEvent(), null);
        Assert.True(game.IsAskingForLeader);
        Assert.False(round.IsCompleted);

        // The question isn't behind the tactical map
        var windows = ConversationPlayer.Descendants((Component)game.Exchange.Resolve<IDialogManager>()).OfType<Dialog>().ToList();
        Assert.Equal(2, windows.Count);
        Assert.True(windows.Single(x => x is not CombatDialog).Depth > windows.OfType<CombatDialog>().Single().Depth);

        game.Exchange.Raise(new RespondEvent(1), null);
        Assert.Equal((PartyMemberId)Base.PartyMember.Drirr, game.Party.Leader.Id);
        game.Finish(() => round.IsCompleted, "round");
        Assert.False(task.IsCompleted); // Only the round is over
    }

    [GameDataFact]
    public void LosingEveryoneInAFightIsLeftToTheBattleTest()
    {
        var game = NewGame();
        StartFight(game);
        game.Exchange.Raise(Event.Parse("change PartyMember.Tom Health SetToMinimum", out _), null);
        game.Do(new CheckLeaderEvent());
        Assert.False(game.Observer.IsGameOver);
        EndFight(game, CombatResult.PartyKilled);
        Assert.True(game.Observer.IsGameOver);
    }

    static void Raise(HeadlessGame game, string text) => game.Exchange.Raise(Event.Parse(text, out _), null);

    // Every scene has its own windows. When the menu is open those of the map don't notice that a game is loaded.
    [GameDataFact]
    public void TheQuestionBelongsToTheGameTest()
    {
        var game = NewGame();
        WithSavedGame(game, () =>
        {
            foreach (bool useMenu in new[] { false, true })
            {
                foreach (IEvent begin in new IEvent[] { new LoadGameEvent(SaveSlot), new NewGameEvent(Base.Map.TorontoBegin, 31, 76) })
                {
                    game.Do("add_party_member PartyMember.Drirr");
                    Raise(game, "change PartyMember.Tom Health SetToMinimum");
                    Assert.True(game.IsAskingForLeader);

                    if (useMenu)
                    {
                        game.Exchange.Raise(new PushSceneEvent(SceneId.MainMenu), null);
                        Assert.False(game.IsAskingForLeader);
                        game.Exchange.Raise(new PopSceneEvent(), null);
                        Assert.True(game.IsAskingForLeader); // Nothing was decided
                        game.Exchange.Raise(new PushSceneEvent(SceneId.MainMenu), null);
                    }

                    game.Exchange.Raise(begin, null);
                    AssertFreshGame(game);
                    Assert.Equal((PartyMemberId)Base.PartyMember.Tom, game.Party.Leader.Id);
                }
            }

            // The next question is asked again
            game.Do("add_party_member PartyMember.Sira");
            game.Do("change PartyMember.Tom Health SetToMinimum");
            Assert.Equal((PartyMemberId)Base.PartyMember.Sira, game.Party.Leader.Id);
        });
    }

    [GameDataFact]
    public void FightsEndWhenAnotherGameBeginsTest()
    {
        var game = NewGame();
        WithSavedGame(game, () =>
        {
            foreach (bool useMenu in new[] { false, true })
            {
                foreach (bool withQuestion in new[] { false, true })
                {
                    foreach (IEvent begin in new IEvent[] { new LoadGameEvent(SaveSlot), new NewGameEvent(Base.Map.TorontoBegin, 31, 76) })
                    {
                        if (withQuestion)
                            game.Do("add_party_member PartyMember.Drirr");

                        var fight = StartFight(game);
                        if (withQuestion)
                        {
                            Raise(game, "change PartyMember.Tom Health SetToMinimum");
                            game.Exchange.Raise(new BeginCombatRoundEvent(), null);
                            Assert.True(game.IsAskingForLeader);
                        }

                        if (useMenu)
                            game.Exchange.Raise(new PushSceneEvent(SceneId.MainMenu), null);

                        game.Exchange.Raise(begin, null);
                        AssertFreshGame(game);
                        Assert.False(fight.IsCompleted);
                        Assert.DoesNotContain(game.Observer.Texts, x => x.StartsWith("text", StringComparison.Ordinal)); // The old chain doesn't go on
                        Assert.Equal(["Tom"], game.Members);
                    }
                }
            }

            CheckChain(game, CombatResult.Victory, "text 1"); // The next fight is a normal one
        });
    }

    static void AssertFreshGame(HeadlessGame game)
    {
        Assert.Equal(SceneId.World2D, game.Scene);
        Assert.Empty(game.Windows);
        Assert.True(game.Exchange.Resolve<IClock>().IsRunning);
        Assert.Empty(game.Exchange.Resolve<IEventManager>().Contexts);

        // Nothing is left of the scenes of the previous game
        game.Exchange.Raise(new PopSceneEvent(), null);
        Assert.Equal(SceneId.World2D, game.Scene);
        foreach (var scene in new[] { SceneId.Combat, SceneId.Inventory, SceneId.World3D, SceneId.World2D })
        {
            game.Exchange.Raise(new SetSceneEvent(scene), null);
            Assert.Empty(game.Windows);
            Assert.DoesNotContain(ConversationPlayer.Descendants((Component)game.Exchange.Resolve<ISceneManager>()), x => x is Battle);
        }
    }

    // The start of the game with the flight to the planet. In the original nothing can be saved in the middle of it.
    [GameDataFact]
    public void NothingIsSavedInTheMiddleOfAnEventChainTest()
    {
        var game = new HeadlessGame();
        var path = SavePath(game);
        try
        {
            var start = game.Exchange.RaiseA(new NewGameEvent(Base.Map.FlightToAlbion, 20, 20), null);
            Assert.False(start.IsCompleted);
            Assert.NotEmpty(game.Exchange.Resolve<IEventManager>().Contexts); // The film is running
            Assert.False(game.State.CanSave);
            game.Observer.Texts.Clear();
            game.Exchange.Raise(new SaveGameEvent(SaveSlot, "test"), null);
            Assert.False(File.Exists(path));
            Assert.Single(game.Observer.Texts); // The player is told

            game.Finish(() => start.IsCompleted, "flight");
            Assert.True(game.State.CanSave);

            // Not in a fight either. This one isn't started by a chain, but by monsters on the map
            var fight = game.Exchange.RaiseA(new EncounterEvent(Base.MonsterGroup.TwoSkrinn1, Base.CombatBackground.Dungeon), null);
            Assert.Empty(game.Exchange.Resolve<IEventManager>().Contexts);
            Assert.False(game.State.CanSave);
            EndFight(game, CombatResult.Victory);
            game.Finish(() => fight.IsCompleted, "fight");
            Assert.True(game.State.CanSave);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".words");
        }
    }

    // The script goes on in the middle of the update of the video that it was waiting for
    [GameDataFact]
    public void ScriptCanStopTheVideoItWaitsForTest()
    {
        var game = NewGame();
        var nodes = new[] { "start_anim 2 0 0 2", "play 1", "stop_anim" }
            .Select((x, i) => new EventNode((ushort)i, Event.Parse(x, out _)))
            .ToArray();
        nodes[0].Next = nodes[1];
        nodes[1].Next = nodes[2];
        var set = new TestEventSet(game.Maps.Current.MapId.ToMapText(), nodes);
        var task = game.Exchange.RaiseA(new TriggerChainEvent(set, 0, new EventSource(game.Maps.Current.MapId, TriggerType.Normal)), null);
        Assert.False(task.IsCompleted);
        game.Finish(() => task.IsCompleted, "video");
    }

    [GameDataFact]
    public void FlightToThePlanetPlaysToItsEndTest()
    {
        var game = new HeadlessGame();
        game.Do(new NewGameEvent(Base.Map.FlightToAlbion, 20, 20));
        Assert.Equal((MapId)Base.Map.HunterClan, game.Maps.Current.MapId);
        Assert.Contains("Rainer", game.Members);
    }

    [GameDataFact]
    public void LookingIntoTheBackpackDoesNotChangeTheLeaderTest()
    {
        var game = NewGame("Drirr");
        game.Do("change_status PartyMember.Tom Insane SetToMaximum");
        game.Do(new SetSceneEvent(SceneId.Inventory));
        game.Do(new SetSceneEvent(SceneId.World2D));
        Assert.Equal((PartyMemberId)Base.PartyMember.Tom, game.Party.Leader.Id);
    }

    [GameDataFact]
    public void LeaderWhoLeavesIsReplacedTest()
    {
        var game = NewGame("Drirr", "Sira");
        game.Do("set_party_leader PartyMember.Sira 0 0");
        Assert.Equal((PartyMemberId)Base.PartyMember.Sira, game.Party.Leader.Id);

        game.Do("remove_party_member PartyMember.Sira");
        Assert.Equal((PartyMemberId)Base.PartyMember.Tom, game.Party.Leader.Id);
        Assert.Equal(Base.PartySheet.Tom, game.State.Leader.Id);
    }

    // ------------------------------------------------------------------ light

    [GameDataFact]
    public void EventsChangeTheLightOfTheMapTest()
    {
        var game = NewGame();
        game.Do(new LoadMapEvent(Base.Map.DeviceMakerDungeon2D));
        int Light() => DungeonLighting.EffectiveLight(game.State, game.Party, game.Maps.Current.MapData, game.Assets);

        Assert.Equal(MapLightingMode.AlwaysLight, game.State.MapLight);
        Assert.Equal(100, Light());

        game.Do("map_lighting NeedTorch 1");
        Assert.Equal(MapLightingMode.AlwaysDark, game.State.MapLight);
        Assert.Equal(0, Light());

        game.Do("map_lighting Normal");
        Assert.Equal(100, Light());

        game.Do("map_lighting NeedTorch 1");
        game.Do(new LoadMapEvent(Base.Map.TorontoBegin)); // It's only for this map
        Assert.Equal(MapLightingMode.AlwaysLight, game.State.MapLight);
    }

    // ------------------------------------------------------------------ switches and items

    [GameDataFact]
    public void ClearQuestBitTest()
    {
        var game = NewGame();
        game.Do("switch Set Switch.Switch236");
        Assert.True(game.State.GetSwitch(Base.Switch.Switch236));
        game.Do("clear_quest_bit Switch.Switch236");
        Assert.False(game.State.GetSwitch(Base.Switch.Switch236));
    }

    [GameDataFact]
    public void ChangeItemIsAllOrNothingTest()
    {
        var game = NewGame();
        int Count() => game.Party.GetItemCount(Base.Item.Canister);
        game.Do("change_item PartyMember.Tom Item.Canister SetToMinimum");
        Assert.Equal(0, Count());

        game.Do("change_item PartyMember.Tom Item.Canister AddAmount 3");
        Assert.Equal(3, Count());

        game.Do("change_item PartyMember.Tom Item.Canister SubtractAmount 4");
        Assert.Equal(3, Count());

        game.Do("change_item PartyMember.Tom Item.Canister SubtractAmount 2");
        Assert.Equal(1, Count());
    }

    // ------------------------------------------------------------------ saved games

    internal const int SaveSlot = 987;
    static string SavePath(HeadlessGame game) => game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{SaveSlot}");

    internal static void WithSavedGame(HeadlessGame game, Action action)
    {
        var path = SavePath(game);
        try
        {
            game.Do($"save_game {SaveSlot} test");
            action();
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".words");
        }
    }

    static byte[] Save(HeadlessGame game, bool loadAgain = false)
    {
        var path = game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{SaveSlot}");
        try
        {
            game.Do($"save_game {SaveSlot} test");
            var bytes = File.ReadAllBytes(path);
            if (loadAgain)
                game.Do(new LoadGameEvent(SaveSlot));
            return bytes;
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".words");
        }
    }

    static SavedGame Load(HeadlessGame game, byte[] bytes)
    {
        using var reader = AlbionSerdes.CreateReader(new MemoryStream(bytes));
        return SavedGame.Serdes(null, AssetMapping.Global, reader, game.Exchange.Resolve<ISpellManager>());
    }

    [GameDataFact]
    public void SaveContainsWhatTheOriginalNeedsTest()
    {
        var game = NewGame("Drirr", "Sira");
        game.Do("set_party_leader PartyMember.Drirr 0 0");
        var bytes = Save(game);

        // Positions as in the original, relative to the header that follows the name and two numbers
        int header = 4 + "test".Length + 8;
        int Read(int offset) => BitConverter.ToUInt16(bytes, header + offset);
        Assert.Equal(300, Read(0xA)); // Map
        Assert.Equal([2, 1, 3, 0, 0, 0], bytes.Skip(header + 0xA6).Take(6)); // Walking order
        Assert.Equal(0, Read(0xC4)); // Light
        Assert.Equal(4, Read(0xC6)); // Music
        Assert.Equal(8 * 48, Read(0xC8)); // Tick of the day
        Assert.Equal(2, Read(0x194)); // Leader. Without him the original doesn't show his portrait
        Assert.Equal([1, 3, 4, 0, 0, 0], Enumerable.Range(0, 6).Select(x => Read(0x196 + 2 * x)));

        Assert.Equal(2, Load(game, bytes).ActiveMember);
    }

    // The original takes the lengths of the files inside of a saved game from those it was delivered with
    [GameDataFact]
    public void FilesInTheSaveAreAsLongAsTheOriginalOnesTest()
    {
        var bytes = Save(NewGame());
        var initial = Path.Combine(GameDataFactAttribute.BasePath, "ALBION", "CD", "XLDLIBS", "INITIAL");
        var expected = Directory.GetFiles(initial, "*.XLD").Select(x => GetLengths(File.ReadAllBytes(x), 0)).Where(x => x.Length > 0).ToList();
        Assert.NotEmpty(expected);

        // Every file starts with its own header
        var magic = "XLD0I"u8.ToArray();
        var actual = Enumerable.Range(0, bytes.Length - magic.Length)
            .Where(i => bytes.AsSpan(i, magic.Length).SequenceEqual(magic))
            .Select(i => GetLengths(bytes, i))
            .Where(x => x.Length > 0)
            .ToList();

        Assert.Equal(expected.Count, actual.Count);
        foreach (var lengths in expected)
            Assert.Contains(actual, x => x.SequenceEqual(lengths));
    }

    static int[] GetLengths(byte[] bytes, int offset)
    {
        int count = BitConverter.ToUInt16(bytes, offset + 6);
        var lengths = Enumerable.Range(0, count).Select(i => BitConverter.ToInt32(bytes, offset + 8 + 4 * i)).ToList();
        while (lengths.Count > 0 && lengths[^1] == 0) // It doesn't matter how many empty ones follow
            lengths.RemoveAt(lengths.Count - 1);
        return [.. lengths];
    }

    [GameDataFact]
    public void LightSurvivesSavingTest()
    {
        var game = NewGame();
        game.Do(new LoadMapEvent(Base.Map.DeviceMakerDungeon2D));
        game.Do("map_lighting NeedTorch 1");
        Assert.Equal(MapLightingMode.AlwaysDark, Load(game, Save(game)).Light);
    }

    [GameDataFact]
    public void LoadingDoesNotStartTheMapAgainTest()
    {
        var game = NewGame();
        Assert.True(game.State.IsNpcDisabled(MapId.None, 23)); // Done by the map
        Assert.NotEmpty(((TestMap)game.Maps.Current).EnteredTiles);
        game.Do("modify_npc_off Clear 23");

        Save(game, true);
        Assert.False(game.State.IsNpcDisabled(MapId.None, 23));
        Assert.Empty(((TestMap)game.Maps.Current).EnteredTiles);
    }

    // While the chains are running the clock stands still
    [GameDataFact]
    public void AutosaveWaitsForTheStartOfTheMapTest()
    {
        var game = NewGame();
        var path = game.Exchange.Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{SaveSlot}");
        game.Exchange.Attach(new Autosaver { Slot = SaveSlot });
        try
        {
            game.Do(new LoadMapEvent(Base.Map.TorontoPart1));
            game.Exchange.FlushQueuedEvents();
            Assert.False(File.Exists(path));

            game.Do(new FastClockEvent(1));
            game.Exchange.FlushQueuedEvents();
            Assert.True(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".words");
        }
    }

    // What the chains at the start of a map do has to be in the save, as they don't run again. The headless game has no
    // tiles and no people, so changes of those can't be seen here.
    [GameDataFact]
    public void NothingIsLostByLoadingTest()
    {
        var game = new HeadlessGame();
        int count = 0, sounds = 0;
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).ToList())
        {
            if (game.Assets.LoadMap(id) is not BaseMapData map)
                continue;

            var zones = new System.Collections.Generic.List<MapEventZone>();
            map.GetZonesOfType(zones, TriggerTypes.MapInit);
            if (zones.Count == 0)
                continue;

            game.Do(new NewGameEvent(id, 20, 20));
            var before = Describe(game);
            sounds += game.Observer.Sounds.Count;
            Save(game, true);
            Assert.Equal(before, Describe(game));
            count++;
        }

        Assert.True(count > 80, $"Only {count} maps");
        Assert.True(sounds > 200, $"Only {sounds} sounds");
    }

    // E.g. the cries of animals. They are over long before the game is saved
    [GameDataFact]
    public void SoundsThatArePlayedOnceAreNotSavedTest()
    {
        var game = NewGame();
        int Count() => Load(game, Save(game)).Sounds.Count(x => x.IsUsed);
        int before = Count();
        Assert.True(before > 0);

        void Play(string text) => game.Do(new TriggerChainEvent(
            new TestEventSet(game.Maps.Current.MapId.ToMapText(), new EventNode(0, Event.Parse(text, out _))),
            0,
            new EventSource(game.Maps.Current.MapId, TriggerType.EveryStep, 5, 6)));

        Play("sound Sample.BubblingWater 50 100 0 11025 LocalLoop");
        Assert.Equal(before, Count());
        Play("sound Sample.BubblingWater 50 100 40 11025 LocalLoop");
        Assert.Equal(before + 1, Count());
        Play("sound None 0 0 0 0 LocalLoop"); // Silence
        Assert.Equal(before, Count());
    }

    static string Describe(HeadlessGame game)
    {
        var map = game.Maps.Current;
        var hidden = Enumerable.Range(0, 96).Where(i => game.State.IsNpcDisabled(MapId.None, (byte)i));
        var off = Enumerable.Range(0, 250).Where(i => game.State.IsChainDisabled(map.MapId, (ushort)i));
        return $"{map.MapId} light {game.State.MapLight} party {string.Join(",", game.Members)} hidden {string.Join(",", hidden)}"
            + $" off {string.Join(",", off)} sounds {string.Join("; ", game.Observer.Sounds)}";
    }

    [GameDataFact]
    public void PositionOn3DMapsIsSavedForTheOriginalTest()
    {
        var game = NewGame();
        game.Do(new LoadMapEvent(Base.Map.Jirinaar));
        var view = Load(game, Save(game)).View3D;

        // The test party always stands on (1, 1), the map has 70 rows of 512 cm
        Assert.Equal(256u, view.X);
        Assert.Equal(69 * 512u + 256, view.Z);
        Assert.Equal(165, view.CameraHeight);
        Assert.Equal(0xC0000000u >> 2, view.CameraAngle);
    }

    [GameDataFact]
    public void GapsInThePartyAreClosedTest()
    {
        HeadlessGame.LoadAssets(); // Registers the types of the ids
        var save = new SavedGame { ActiveMember = 5 };
        save.ActiveMembers[0] = Base.PartyMember.Tom;
        save.ActiveMembers[2] = Base.PartyMember.Sira;
        save.ActiveMembers[4] = Base.PartyMember.Joe;
        new byte[] { 1, 0, 3, 0, 5, 0 }.CopyTo(save.CombatPositions, 0);
        save.TryAddActiveSpell(4, 1, 7, 50); // Belongs to Sira, not to a place in the party

        save.CloseGapsInParty();
        Assert.Equal([Base.PartyMember.Tom, Base.PartyMember.Sira, Base.PartyMember.Joe, PartyMemberId.None, PartyMemberId.None, PartyMemberId.None], save.ActiveMembers);
        Assert.Equal([1, 3, 5, 0, 0, 0], save.CombatPositions);
        Assert.Equal(3, save.ActiveMember);
        Assert.Equal(50, save.GetActiveSpellPct(4, 1));
        Assert.Equal(7, save.ActiveSpells[2 + 3 * 6 + 2]); // Hours in the pair of the fourth person
    }
}
