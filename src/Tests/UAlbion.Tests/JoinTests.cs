using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using Xunit;
using Xunit.Abstractions;

namespace UAlbion.Tests;

/// <summary>
/// Everybody of the party has to know where he is, from the moment he joins. The program ended when somebody had joined on a map in 3D and became the leader before the
/// party had left it: the first one who asked for the place of the leader got none
/// </summary>
[Collection(GameDataCollection.Name)]
public class JoinTests(ITestOutputHelper output)
{
    const string InTown = "Map.Jirinaar 45 54", InDungeon = "Map.Drinno 32 8", OnShip = "Map.TorontoBegin 31 76"; // 3D with people, 3D, 2D
    static readonly Base.PartyMember[] Companions =
        [Base.PartyMember.Rainer, Base.PartyMember.Drirr, Base.PartyMember.Sira, Base.PartyMember.Mellthas, Base.PartyMember.Harriet, Base.PartyMember.Joe, Base.PartyMember.Khunag, Base.PartyMember.Siobhan];

    public static TheoryData<string, string> Everybody
    {
        get
        {
            var all = new TheoryData<string, string>();
            foreach (var map in (string[])[InTown, InDungeon, OnShip])
                foreach (var member in Companions)
                    all.Add(map, member.ToString());
            return all;
        }
    }

    static HeadlessGame Begin(string map)
    {
        var game = new HeadlessGame(true);
        game.Do($"new_game {map}");
        game.Do("dismiss_message");
        game.Run(0.3f);
        return game;
    }

    static void Join(HeadlessGame game, PartyMemberId id) => game.Do(new AddPartyMemberEvent(id, 0, 0));
    static void Lead(HeadlessGame game, PartyMemberId id) => game.Exchange.Raise(new SetPartyLeaderEvent(id, 3, 0), null);

    // All of them are where the leader is, or on 2D maps behind him, and time goes on
    static void Check(HeadlessGame game, Vector3 place, string what)
    {
        game.Run(0.5f);
        Assert.True((game.Party.Leader.GetPosition() - place).Length() < 0.01f, $"{what}: {game.Party.Leader.GetPosition()} instead of {place}");
        foreach (var member in game.Party.StatusBarOrder)
            Assert.True((member.GetPosition() - place).Length() < 8, $"{what}, {member}: {member.GetPosition()}");

        // Those who are seen on a 2D map: the leader goes first
        var seen = ConversationPlayer.Descendants((Component)game.Exchange.Resolve<ISceneManager>().ActiveScene).Where(x => x is LargePlayer or SmallPlayer).ToList();
        if (game.Scene != SceneId.World2D)
            return;

        static PartyMemberId id(IComponent x) => (PartyMemberId)x.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Single(f => f.FieldType == typeof(PartyMemberId)).GetValue(x)!;
        Assert.Equal(game.Party.WalkOrder.Where(x => (game.State.GetSheet(x.Id.ToSheet()).Combat.Conditions & UAlbion.Formats.Assets.Sheets.PlayerConditions.Unconscious) == 0).Select(x => x.Id), seen.Select(id));
        Assert.Empty(game.Observer.Errors);
    }

    [GameDataTheory]
    [MemberData(nameof(Everybody))]
    public void WhoeverJoinsCanLeadAtOnce(string map, string name)
    {
        var game = Begin(map);
        PartyMemberId id = Enum.Parse<Base.PartyMember>(name), tom = Base.PartyMember.Tom;
        var place = game.Party.Leader.GetPosition();
        Join(game, id);
        Check(game, place, "joined");
        Lead(game, id);
        Assert.Equal(id, game.Party.Leader.Id);
        Check(game, place, "leads");
        Lead(game, tom);
        Check(game, place, "Tom again");

        // He leaves, comes back, and leads again, also after a look into the backpack
        game.Do(new RemovePartyMemberEvent(id, 1, 0));
        Check(game, place, "left");
        Join(game, id);
        game.Do(new InventoryOpenEvent(id));
        game.Run(0.3f);
        Lead(game, id);
        game.Do(new InventoryCloseEvent());
        Check(game, place, "came back and leads");

        // The leader leaves, and somebody else has to go on
        game.Do(new RemovePartyMemberEvent(id, 1, 0));
        Assert.Equal(tom, game.Party.Leader.Id);
        Check(game, place, "the leader has left");
    }

    /// <summary>Who falls is no longer seen, and the player chooses another leader. Then he is healed and leads again</summary>
    [GameDataTheory]
    [InlineData(InTown)]
    [InlineData(InDungeon)]
    [InlineData(OnShip)]
    public void TheLeaderFalls(string map)
    {
        var game = Begin(map);
        var place = game.Party.Leader.GetPosition();
        Join(game, Base.PartyMember.Drirr);
        Join(game, Base.PartyMember.Sira);
        Lead(game, Base.PartyMember.Sira);
        game.Do(new DataChangeEvent((TargetId)(PartyMemberId)Base.PartyMember.Sira, ChangeProperty.Health, NumericOperation.SubtractAmount, 30000));
        game.Do(new CheckLeaderEvent());
        Assert.NotEqual((PartyMemberId)Base.PartyMember.Sira, game.Party.Leader.Id);
        Check(game, place, "has fallen");
        game.Do(new DataChangeEvent((TargetId)(PartyMemberId)Base.PartyMember.Sira, ChangeProperty.Health, NumericOperation.AddAmount, 10));
        Lead(game, Base.PartyMember.Sira);
        Check(game, place, "is healed and leads");
    }

    /// <summary>In the middle of a scene nobody is asked who should lead. The first one who can does, which needn't be the one who walked second</summary>
    [GameDataTheory]
    [InlineData(InTown)]
    [InlineData(OnShip)]
    public void TheLeaderLeavesInTheDark(string map)
    {
        var game = Begin(map);
        var place = game.Party.Leader.GetPosition();
        foreach (var x in (PartyMemberId[])[Base.PartyMember.Drirr, Base.PartyMember.Sira, Base.PartyMember.Mellthas])
            Join(game, x);
        Lead(game, Base.PartyMember.Sira);
        Lead(game, Base.PartyMember.Mellthas); // Now they walk in another order than the portraits
        Assert.Equal((PartyMemberId)Base.PartyMember.Sira, game.Party.WalkOrder[1].Id);
        game.Do("fade_to_black");
        Assert.True(game.Exchange.Resolve<IScreenFade>().IsDark);
        game.Do(new RemovePartyMemberEvent(Base.PartyMember.Mellthas, 1, 0));
        Assert.Equal((PartyMemberId)Base.PartyMember.Tom, game.Party.Leader.Id);
        game.Do("fade_from_black");
        Check(game, place, "in the dark");
    }

    /// <summary>Everybody joins somewhere, and one of them on a map in 3D: Rainer in Jirinaar</summary>
    [GameDataFact]
    public void WhereTheyJoin()
    {
        var game = new HeadlessGame(true);
        var found = new List<(MapId Map, MapType Type, PartyMemberId Who)>();
        foreach (var id in AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map))
        {
            if (game.Assets.LoadMap(id) is not BaseMapData map)
                continue;

            var events = map.Events.Select(x => x.Event).ToList();
            foreach (var sheet in map.Npcs.Where(x => x != null && x.Id.Type is AssetType.NpcSheet or AssetType.PartySheet).Select(x => game.Assets.LoadSheet((SheetId)x.Id)).Where(x => x != null))
                foreach (var set in (EventSetId[])[sheet.EventSetId, sheet.WordSetId])
                    if (!set.IsNone && game.Assets.LoadEventSet(set) is { } talk)
                        events.AddRange(talk.Events.Select(x => x.Event));

            // Those without a sheet can have a talk of their own
            foreach (var set in map.Npcs.Where(x => x?.Id.Type == AssetType.EventSet).Select(x => game.Assets.LoadEventSet((EventSetId)x.Id)).Where(x => x != null))
                events.AddRange(set.Events.Select(x => x.Event));
            foreach (var script in events.OfType<DoScriptEvent>().Select(x => game.Assets.LoadScript(x.ScriptId)).Where(x => x != null).ToList())
                events.AddRange(script.OfType<IMapEvent>());
            found.AddRange(events.OfType<AddPartyMemberEvent>().Where(x => !x.PartyMemberId.IsNone).Select(x => ((MapId)id, map.MapType, x.PartyMemberId)));
        }

        foreach (var x in found.Distinct().GroupBy(x => (x.Map, x.Type)))
            output.WriteLine($"{x.Key.Map} {x.Key.Type}: {string.Join(", ", x.Select(y => y.Who))}");
        Assert.Empty(Companions.Select(x => (PartyMemberId)x).Except(found.Select(x => x.Who)));
        Assert.Equal([((MapId)Base.Map.Jirinaar, (PartyMemberId)Base.PartyMember.Rainer)], found.Where(x => x.Type is MapType.ThreeD).Select(x => (x.Map, x.Who)).Distinct());
    }
}
