using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>People on 2D maps drawn larger than the map around them. It is only the drawing, but one hits what one sees</summary>
[Collection(GameDataCollection.Name)]
public class PeopleSizeTests
{
    static readonly float[] Scales = [1, 1.25f, 1.4f];
    readonly HeadlessGame _game = new(true);
    void Raise(IEvent e) => _game.Exchange.Raise(e, null);
    void Set(int size) => V.User.Gameplay.PeopleSize.Write(_game.Exchange.Resolve<ISettings>(), size);
    IEnumerable<IComponent> Everything => ConversationPlayer.Descendants((IComponent)_game.Exchange.Resolve<ISceneManager>().ActiveScene)
        .Concat(ConversationPlayer.Descendants((IComponent)_game.Exchange.Resolve<IMapManager>())).Distinct();

    List<MapSprite> Begin(string place)
    {
        _game.Do("new_game " + place);
        foreach (var name in (string[])["Drirr", "Sira", "Mellthas"])
            _game.Do("add_party_member PartyMember." + name);
        _game.Run(1);
        Raise(new StopClockEvent());
        return Everything.OfType<MapSprite>().Where(x => x.IsActive && ((SpriteId)x.Id).Type is AssetType.NpcLargeGfx or AssetType.NpcSmallGfx or AssetType.PartyLargeGfx or AssetType.PartySmallGfx).ToList();
    }

    /// <summary>The middle of the lower edge of the picture</summary>
    static Vector2 Feet(MapSprite x)
    {
        var size = x.Size * x.Scale;
        return new Vector2(x.Position.X, x.Position.Y) + ((x.Flags & SpriteFlags.AlignmentMask) == SpriteFlags.LeftAligned ? new Vector2(size.X / 2, size.Y) : Vector2.Zero);
    }

    void NextPicture() // The party is only placed with the clock
    {
        Raise(new StartClockEvent());
        Raise(new FastClockEvent(1));
        Raise(new StopClockEvent());
        Raise(new PrepareFrameEvent());
    }

    [GameDataTheory]
    [InlineData("Map.Arjano2D 30 30")]
    [InlineData("Map.HunterClan 64 62")]
    [InlineData("Map.Nakiridaani 120 120")]
    [InlineData("Map.GratogelNorth 125 104")]
    public void TheFeetStayWhereTheyAre(string place)
    {
        Assert.Equal(1, V.User.Gameplay.PeopleSize.Read(_game.Exchange.Resolve<ISettings>())); // A quarter larger, if nobody has chosen
        var people = Begin(place);
        Assert.Equal(4, people.Count(x => ((SpriteId)x.Id).Type is AssetType.PartyLargeGfx or AssetType.PartySmallGfx));
        Assert.True(people.Count > 5, $"{people.Count}");
        Dictionary<MapSprite, (Vector2 Feet, float Depth)> before = null;
        for (int size = 0; size < 3; size++)
        {
            Set(size);
            NextPicture();
            before ??= people.ToDictionary(x => x, x => (Feet(x), x.Position.Z));
            foreach (var x in people)
            {
                Assert.Equal(PeopleSizes.IsFigure((SpriteId)x.Id) ? Scales[size] : 1, x.Scale);
                Assert.InRange(Vector2.Distance(before[x].Feet, Feet(x)), 0, 1.01f); // The clock has moved on by one of its ticks
                Assert.Equal(before[x].Depth, x.Position.Z, 0.0002f); // Behind and in front of the same things
            }
        }
    }

    /// <summary>
    /// Every picture that anybody on a 2D map has. Whatever is a thing for the data on one map is no figure anywhere, and people, their children and monsters always are
    /// </summary>
    [GameDataFact]
    public void ThingsAndAnimalsDoNotGrow()
    {
        var assets = HeadlessGame.LoadAssets().Resolve<IAssetManager>();
        var used = AssetMapping.Global.EnumerateAssetsOfType(AssetType.Map).Select(x => assets.LoadMap(x)).OfType<MapData2D>()
            .SelectMany(x => x.Npcs).Where(x => x != null && !x.SpriteOrGroup.IsNone).Select(x => (Picture: (SpriteId)x.SpriteOrGroup, x.Type)).Distinct().ToList();
        Assert.True(used.Count > 150);
        Assert.All(used.Where(x => x.Type == NpcType.Prop), x => Assert.False(PeopleSizes.IsFigure(x.Picture), $"{x.Picture}"));
        Assert.All(used.Where(x => x.Type == NpcType.Monster), x => Assert.True(PeopleSizes.IsFigure(x.Picture), $"{x.Picture}"));
        Assert.Equal(["CPU", "CatLivestock", "Flies", "InsectSwarm", "InsectSwarm2", "LargeInsect", "Parrot", "Pig", "ScoutShip", "Ship", "Toad"],
            used.Select(x => x.Picture).Distinct().Where(x => !PeopleSizes.IsFigure(x)).Select(x => x.ToString().Split('.')[1]).Order(StringComparer.Ordinal));
    }

    /// <summary>Wherever a part of somebody is seen, it is he who is meant, and with several the one in front. Where nobody is seen nobody is</summary>
    [GameDataTheory]
    [InlineData("Map.Arjano2D 30 30", 0)]
    [InlineData("Map.Arjano2D 30 30", 1)]
    [InlineData("Map.Arjano2D 30 30", 2)]
    [InlineData("Map.GratogelNorth 125 104", 1)]
    [InlineData("Map.GratogelNorth 125 104", 2)]
    public void OneHitsWhatOneSees(string place, int size)
    {
        Set(size);
        Begin(place);
        NextPicture();
        var manager = Everything.OfType<NpcManager2D>().Single();
        var people = ConversationPlayer.Descendants(manager).OfType<Npc2D>().Where(x => x.IsActive && x.State.Type != NpcType.Prop).ToList();
        Assert.True(people.Count > 3);
        var figures = people.Where(x => PeopleSizes.IsFigure((SpriteId)x.State.SpriteOrGroup)).ToList();
        var (first, second) = (figures[0], figures[1]); // One of them in front of the other
        Raise(new NpcJumpEvent(second.Number, first.State.X, first.State.Y + 1));
        Raise(new PrepareFrameEvent());
        int beside = 0, behind = 0;
        foreach (var person in people)
        {
            var sprite = Everything.OfType<MapSprite>().SingleOrDefault(x => ReferenceEquals(x.SelectionCallback?.Invoke(), person));
            if (sprite is not { IsActive: true }) // Somewhere else at this time of the day
                continue;

            var (feet, area) = (Feet(sprite), sprite.Size * sprite.Scale);
            for (float x = -area.X / 2 + 0.5f; x < area.X / 2; x += 2)
            {
                for (float y = 0.5f; y < area.Y; y += 2)
                {
                    var point = feet + new Vector2(x, -y);
                    var (tileX, tileY) = ((int)(point.X / 16), (int)(point.Y / 16));
                    var found = manager.FindPerson(tileX, tileY, point);
                    if (sprite.Scale == 1) // As before: by squares, and whoever is on his way can be half a square beside them
                    {
                        if (size == 0)
                            Assert.Equal(manager.FindPerson(tileX, tileY), found);
                        continue;
                    }

                    Assert.NotNull(found);
                    var there = people.Where(p => p.Covers(tileX, tileY) || p.Covers(point)).ToList();
                    Assert.True(there.All(p => p.State.PixelY <= found.State.PixelY), $"{person} at {x}, {y}: {found}");
                    if (there.Any(p => p.State.PixelY < found.State.PixelY))
                        behind++;
                    if (manager.FindPerson(tileX, tileY) == null)
                        beside++; // Only seen because he is larger
                }
            }

            // Two pixels beside him, or above his hair, it isn't he any more, unless it is one of his squares
            for (float y = 0.5f; y < area.Y; y += 2)
                foreach (var x in (float[])[-area.X / 2 - 2, area.X / 2 + 2])
                    IsNobody(feet + new Vector2(x, -y));

            IsNobody(feet - new Vector2(0, area.Y + 2));
            void IsNobody(Vector2 point)
            {
                var (tileX, tileY) = ((int)(point.X / 16), (int)(point.Y / 16));
                if (manager.FindPerson(tileX, tileY, point) == person)
                    Assert.True(person.Covers(tileX, tileY), $"{person} at {point - feet}");
            }

            var above = feet - new Vector2(0, MathF.Max(area.Y, 48) + 20);
            var (aboveX, aboveY) = ((int)(above.X / 16), (int)(above.Y / 16));
            if (!people.Any(x => x != person && x.Covers(aboveX, aboveY) || x.Covers(above)))
                Assert.Null(manager.FindPerson(aboveX, aboveY, above));
        }

        Assert.Equal(size > 0, beside > 0);
        Assert.True(size == 0 || behind > 0);
    }

    /// <summary>The whole way from the pointer to the menu: at the hair of somebody, which is only there because he is larger</summary>
    [GameDataTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void TheMenuIsThatOfThePerson(int size)
    {
        Set(size);
        Begin("Map.Arjano2D 30 30");
        NextPicture();
        var headings = new List<string>();
        _game.Exchange.Attach(new AdHocComponent("menu", x => x.On<ContextMenuEvent>(e => headings.Add(string.Concat(e.Heading.GetBlocks().Select(b => b.Text))))));
        var manager = Everything.OfType<NpcManager2D>().Single();
        var person = ConversationPlayer.Descendants(manager).OfType<Npc2D>().First(x => x is { IsActive: true, IsPerson: true });
        var sprite = Everything.OfType<MapSprite>().Single(x => ReferenceEquals(x.SelectionCallback?.Invoke(), person));
        var area = sprite.Size * sprite.Scale;
        string Ask(Vector2 point)
        {
            headings.Clear();
            Raise(new WorldCoordinateSelectEvent { Origin = new Vector3(point, 1), Direction = -Vector3.UnitZ, Selections = [] });
            Raise(new ShowMapMenuEvent(null, null));
            Raise(new CloseWindowEvent());
            return Assert.Single(headings);
        }

        var hair = Feet(sprite) - new Vector2(0, area.Y - 0.5f);
        Assert.Null(manager.FindPerson((int)(hair.X / 16), (int)(hair.Y / 16)));
        var ofPerson = Ask(hair);
        Assert.Equal(ofPerson, Ask(Feet(sprite) - new Vector2(0, 8)));
        Assert.NotEqual(ofPerson, Ask(hair - new Vector2(0, 40)));

        // While the right button is held the mark stays in the reach of the party, and somebody farther away isn't meant any more although the pointer is on him
        var leader = _game.Exchange.Resolve<IParty>().Leader.GetPosition();
        Assert.True(MathF.Abs(hair.X / 16 - leader.X) > 4 || MathF.Abs(hair.Y / 16 - leader.Y) > 4);
        Raise(new UiRightClickEvent());
        Assert.NotEqual(ofPerson, Ask(hair));
    }
}
