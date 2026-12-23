using System;
using System.Numerics;
using UAlbion.Formats;
using UAlbion.Game.Entities.Map3D;
using Xunit;

namespace UAlbion.Game.Tests;

public class FacingTests
{
    [Theory]
    [InlineData(Direction.North, 0, -1)]
    [InlineData(Direction.East, 1, 0)] // X grows to the east like the coordinates of the map
    [InlineData(Direction.South, 0, 1)]
    [InlineData(Direction.West, -1, 0)]
    public void CameraLooksWhereThePartyIsFacingTest(Direction direction, float x, float z)
    {
        // This is how the camera turns its yaw into a direction
        var look = Vector3.Transform(-Vector3.UnitZ, Quaternion.CreateFromYawPitchRoll(Facing.ToYaw(direction), 0, 0));
        Assert.Equal(x, look.X, 0.001f);
        Assert.Equal(z, look.Z, 0.001f);
        Assert.Equal(direction, Facing.FromLookDirection(look));
    }

    [Fact]
    public void FacingIsRoundedToTheNearestDirectionTest()
    {
        var look = Vector3.Transform(-Vector3.UnitZ, Quaternion.CreateFromYawPitchRoll(-MathF.PI / 2 + 0.5f, 0, 0));
        Assert.Equal(Direction.East, Facing.FromLookDirection(look));
    }
}
