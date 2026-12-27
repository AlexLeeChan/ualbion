using System;
using System.Linq;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Input;
using UAlbion.Game.Magic;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>Eyes, hands and feet of the party on 3D maps</summary>
public class Walking3DTests
{
    static float Column(Vector2 scale, float x, float distance) => 180 + 180 * scale.X * x / distance;

    [Fact]
    public void TheViewHasTheAnglesOfTheOriginal()
    {
        // 360 x 240 pixels with a status bar of 48. In the original a wall that begins 256 cm to the left and 768 cm away is at column 32
        var (scale, horizon) = DungeonCamera.Fit(new Vector2(360, 240), 48, 0);
        Assert.Equal(32.3f, Column(scale, -256, 768), 0.1f);
        Assert.Equal(1 - 2 * 96 / 240.0f, horizon, 0.001f); // In the middle of the upper 192 rows

        float row(float height, float distance) => 120 * (1 - horizon - scale.Y * height / distance);
        Assert.Equal(96 + 165 * 430.3f / 1000, row(-165, 1000), 0.1f);
    }

    [Theory]
    [InlineData(1440, 960, 4)]
    [InlineData(1920, 1080, 4)]
    [InlineData(1000, 1000, 2)]
    public void OtherWindowsShowTheSameHeight(int width, int height, int guiScale)
    {
        var (scale, horizon) = DungeonCamera.Fit(new Vector2(width, height), 48 * guiScale, 25);
        float pixel = (height - 48 * guiScale) / 192.0f;
        Assert.Equal(DungeonCamera.FocalWidth, scale.X * width / 2 / pixel, 0.01f);
        Assert.Equal(DungeonCamera.FocalHeight, scale.Y * height / 2 / pixel, 0.01f);
        Assert.Equal(96 + 25, (1 - horizon) * height / 2 / pixel, 0.01f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheHorizonIsWhereItShouldBe(bool isInverted)
    {
        var projection = MatrixUtil.CreatePerspective(isInverted, false, true, new Vector2(2, 3), 0.25f, 10, 1000);
        var far = Vector4.Transform(new Vector4(0, 0, -900, 1), projection);
        Assert.Equal(isInverted ? -0.25f : 0.25f, far.Y / far.W, 0.0001f);
        var side = Vector4.Transform(new Vector4(100, 100, -100, 1), projection);
        Assert.Equal(2, side.X / side.W, 0.0001f);
        Assert.Equal(isInverted ? -3.25f : 3.25f, side.Y / side.W, 0.0001f);
    }

    [Fact]
    public void LookingUpAndDownHasALimit()
    {
        var camera = new DungeonCamera { Horizon = 25 };
        Assert.Equal(25, camera.Horizon, 0.01f);
        camera.Horizon += 200;
        Assert.Equal(93, camera.Horizon, 0.01f);
        camera.Horizon = -500;
        Assert.Equal(-93, camera.Horizon, 0.01f);
    }

    [Theory] // Middle row, column by column, then the other rows
    [InlineData(10, 60, View3DZone.TurnLeft)]
    [InlineData(119, 60, View3DZone.TurnLeft)]
    [InlineData(120, 60, View3DZone.Forward)]
    [InlineData(240, 60, View3DZone.TurnRight)]
    [InlineData(50, 18, View3DZone.ForwardLeft)]
    [InlineData(300, 18, View3DZone.ForwardRight)]
    [InlineData(10, 115, View3DZone.StrafeLeft)]
    [InlineData(180, 130, View3DZone.None)]
    [InlineData(350, 153, View3DZone.StrafeRight)]
    [InlineData(10, 160, View3DZone.BackLeft)]
    [InlineData(180, 154, View3DZone.Back)]
    [InlineData(300, 190, View3DZone.BackRight)]
    [InlineData(300, 192, View3DZone.StatusBar)]
    [InlineData(19, 19, View3DZone.Left90)]
    [InlineData(340, 0, View3DZone.Right90)]
    [InlineData(0, 172, View3DZone.Left180)]
    [InlineData(359, 191, View3DZone.Right180)]
    [InlineData(144, 1, View3DZone.LookUp)]
    [InlineData(143, 1, View3DZone.Forward)] // Between the button and the left column
    [InlineData(215, 190, View3DZone.LookDown)]
    public void MouseZones(int x, int y, View3DZone expected)
    {
        var position = new Vector2(x, y);
        Assert.Equal(expected, View3DZones.FindWithCorners(position));
        Assert.False(View3DZones.IsButton(View3DZones.Find(position)) && y < 192);
    }

    [Fact]
    public void TheMouseIsFasterThanTheKeysAtTheEdge()
    {
        Assert.Equal(230 / 166.0f, View3DZones.GetMovement(View3DZone.Forward, new Vector2(180, 0)).Velocity.Y, 0.001f);
        Assert.Equal(115 / 166.0f, View3DZones.GetMovement(View3DZone.Forward, new Vector2(180, 57.5f)).Velocity.Y, 0.001f);
        Assert.Equal(-60 / 40.0f, View3DZones.GetMovement(View3DZone.TurnLeft, new Vector2(0, 60)).Yaw, 0.001f);
        Assert.Equal(-100 / 67.0f, View3DZones.GetMovement(View3DZone.StrafeLeft, new Vector2(0, 130)).Velocity.X, 0.001f);
        Assert.True(View3DZones.GetMovement(View3DZone.BackRight, new Vector2(359, 191)) is { Velocity: { X: 0, Y: < -1.4f }, Yaw: > 1.4f });
    }

    [Fact]
    public void LinesBetweenFields()
    {
        Assert.Empty(FieldLine.Between((3, 3), (3, 3)));
        Assert.Empty(FieldLine.Between((3, 3), (4, 4)));
        Assert.Equal([(4, 3), (5, 3)], FieldLine.Between((3, 3), (6, 3)));
        Assert.Equal([(3, 2), (3, 1)], FieldLine.Between((3, 3), (3, 0)));
        Assert.Equal([(1, 0), (2, 1), (3, 1)], FieldLine.Between((0, 0), (4, 2)));
        Assert.Equal([(0, 0), (1, 0), (2, 1)], FieldLine.Between((0, 0), (4, 2), true)); // Shifted by one
    }

    [Theory]
    [InlineData(TriggerTypes.Examine, 8, false, null)]
    [InlineData(TriggerTypes.Examine, 9, false, Base.SystemText.MapPopup_TooFarAway)]
    [InlineData(TriggerTypes.Examine, 8, true, null)] // One can see it nevertheless
    [InlineData(TriggerTypes.TalkTo, 6, false, null)]
    [InlineData(TriggerTypes.TalkTo, 7, false, Base.SystemText.MapPopup_TooFarAwayToTalkTo)]
    [InlineData(TriggerTypes.Manipulate, 4, false, null)]
    [InlineData(TriggerTypes.Manipulate, 5, false, Base.SystemText.MapPopup_TooFarAwayToTouch)]
    [InlineData(TriggerTypes.Take, 4, true, Base.SystemText.MapPopup_Blocked)]
    [InlineData(TriggerTypes.Take | TriggerTypes.Examine, 9, false, Base.SystemText.MapPopup_TooFarAway)]
    [InlineData(TriggerTypes.Take | TriggerTypes.Examine, 6, false, Base.SystemText.MapPopup_TooFarAwayToTouch)]
    public void Reach(TriggerTypes deeds, int fields, bool isBlocked, Base.SystemText? expected)
    {
        int distance = Reach3D.Distance((10, 10), (10, 10 + fields), 512);
        Assert.Equal(expected, Reach3D.GetHint(deeds, distance, isBlocked));
        if (BitOperations.IsPow2((int)deeds))
            Assert.Equal(expected != null, Reach3D.GetObstacle(deeds, distance, isBlocked) != null);
    }

    [Fact]
    public void ReachCountsInCentimetres()
    {
        Assert.Equal(4 * 512, Reach3D.Distance((0, 0), (3, 3), 512)); // 4.2 fields
        Assert.Equal(8 * 256, Reach3D.Distance((0, 0), (8, 1), 256)); // Twice as many of the small ones
    }

    [Fact]
    public void Light()
    {
        // Full light only depends on the map, darkness leaves a quarter of the view
        Assert.Equal(1096 - 906 / 4, DungeonLighting.ShadeFactor(190, 0));
        Assert.True(DungeonLighting.ShadeFactor(190, 100) is >= 190 and < 230); // Rounding
        var steps = Enumerable.Range(0, 101).Select(x => DungeonLighting.ShadeFactor(100, x)).ToList();
        Assert.Equal(steps.OrderDescending(), steps);
        Assert.True(steps[0] - steps[50] > 2 * (steps[50] - steps[100])); // The first half helps more
    }

    static readonly LabyrinthData Lab = MakeLab();
    static LabyrinthData MakeLab()
    {
        var lab = new LabyrinthData { WallWidth = 9 };
        lab.Objects.Add(new LabyrinthObject { MapWidth = 100, MapHeight = 180, Collision = 8 });
        lab.Objects.Add(new LabyrinthObject { MapWidth = 100, MapHeight = 180, Collision = 0 });
        return lab;
    }

    static ObjectGroup Group(params SubObject[] objects)
    {
        var group = new ObjectGroup();
        objects.CopyTo(group.SubObjects, 0);
        return group;
    }

    [Fact]
    public void ObjectsAreMeasuredFromTheSouthWestCorner()
    {
        var group = Group(new SubObject(0, 100, 0, 400), new SubObject(1, 300, 0, 100));
        Assert.True(Collider3D.Hits(group, Lab, new Vector2(float.NaN), new Vector2(100, 400), 0));
        Assert.True(Collider3D.Hits(group, Lab, new Vector2(float.NaN), new Vector2(50, 350), 0));
        Assert.False(Collider3D.Hits(group, Lab, new Vector2(float.NaN), new Vector2(150, 400), 0)); // The far edge doesn't belong to it
        Assert.False(Collider3D.Hits(group, Lab, new Vector2(float.NaN), new Vector2(100, 100), 0));
        Assert.False(Collider3D.Hits(group, Lab, new Vector2(float.NaN), new Vector2(300, 100), 0)); // Not solid
        Assert.False(Collider3D.Hits(group, Lab, new Vector2(float.NaN), new Vector2(100, 400), 1)); // Not solid for ghosts
    }

    [Theory]
    [InlineData(7, 0.25f)]
    [InlineData(8, 0.5f)]
    [InlineData(10, 2)]
    public void ObjectsMoveCloserTogetherInSmallFields(int log, float scale)
    {
        // Everywhere the coordinates are those for fields of 512 cm
        var lab = new LabyrinthData { WallWidth = (ushort)log };
        lab.Objects.Add(new LabyrinthObject { MapWidth = 20, MapHeight = 180, Collision = 8 });
        Assert.Equal(new Vector3(400, 200, 100) * scale, lab.Place(new SubObject(0, 400, 200, 100)));
        Assert.True(Collider3D.Hits(Group(new SubObject(0, 400, 200, 100)), lab, new Vector2(float.NaN), new Vector2(400 * scale, 100 * scale), 0));
        Assert.False(Collider3D.Hits(Group(new SubObject(0, 400, 200, 100)), lab, new Vector2(float.NaN), new Vector2(400 * scale + 10, 100 * scale), 0));
    }

    [Fact]
    public void PeopleAreInTheWayWhereTheyAre()
    {
        var person = Group(new SubObject(0, 256, 0, 256));
        bool hits(float x, float y, bool original = false) => NpcBodyCollider3D.Hits(person, Lab, new Vector2(5.5f), new Vector2(float.NaN), new Vector2(x, y), 0, original);
        Assert.True(hits(5.5f, 5.5f));
        Assert.True(hits(5.59f, 5.41f));
        Assert.False(hits(5.61f, 5.5f));
        Assert.False(hits(6.05f, 5.5f));

        // The original adds up two distances where one of them would be right
        Assert.True(hits(5.54f, 5.5f, true));
        Assert.False(hits(5.56f, 5.5f, true));
        Assert.True(hits(6.04f, 5.5f, true)); // A ghost of him on the border of the next field
    }

    [Fact]
    public void DailyPlans()
    {
        NpcWaypoint a = new(10, 20), b = new(11, 20), nowhere = new(0, 0);
        Assert.Equal(new Vector2(10.75f, 20.5f), Npc3D.PathPosition(a, b, 0.25f));
        Assert.Equal(Vector2.Zero, Npc3D.PathPosition(a, nowhere, 0.25f));
        Assert.Equal(Vector2.Zero, Npc3D.PathPosition(nowhere, b, 0.75f));
    }

    sealed class Walls(params (int, int)[] fields) : ICollisionManager
    {
        public bool IsOccupied(int fromX, int fromY, int toX, int toY) => IsTileBlocked(toX, toY, 0);
        public bool IsTileBlocked(int x, int y, int collisionClass) => fields.Contains((x, y));
        public bool HitsObjectAt(float posX, float posZ, int collisionClass) => false;
        public bool IsBlockedAt(float posX, float posZ, int collisionClass) => false;
        public void Register(IMovementCollider collider) { }
        public void Unregister(IMovementCollider collider) { }
    }

    [Fact]
    public void GlidingAlongAWall()
    {
        var walls = new Walls((5, 4), (6, 4), (7, 4));
        var step = new Vector2(0.02f, -0.02f); // North-east
        Assert.Equal(new Vector2(0.02f, 0), Collision3DStep.Slide(walls, new Vector2(5.5f, 5.26f), step, 0.25f, 0));
        Assert.Equal(step, Collision3DStep.Slide(walls, new Vector2(5.5f, 5.5f), step, 0.25f, 0));

        // In a corner where both ways are open on their own, the original compares east with north
        var corner = new Walls((6, 4));
        var position = new Vector2(5.74f, 5.26f);
        Assert.Equal(new Vector2(0, -0.03f), Collision3DStep.Slide(corner, position, new Vector2(0.02f, -0.03f), 0.25f, 0));
        Assert.Equal(new Vector2(0.03f, 0), Collision3DStep.Slide(corner, position, new Vector2(0.03f, -0.02f), 0.25f, 0));
    }

    [Theory]
    [InlineData(1024, 256)]
    [InlineData(512, 128)]
    [InlineData(256, 64)]
    [InlineData(128, 50)] // At least half a metre
    public void DistanceToWalls(int size, int cm) => Assert.Equal(cm, Collision3DStep.MarginFor(size) * size, 0.001f);

    [Fact]
    public void WhoSeesTheParty()
    {
        bool wall(int x, int y) => (x, y) == (5, 0);
        Assert.False(Npc3D.IsInLineOfSight(wall, (0, 0), (9, 0)));
        Assert.True(Npc3D.IsInLineOfSight(wall, (0, 0), (4, 0)));
        Assert.True(Npc3D.IsInLineOfSight(wall, (0, 0), (6, 0))); // The last field before the party isn't looked at
        Assert.True(Npc3D.IsInLineOfSight(wall, (0, 0), (0, 0)));
    }
}
