using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid;
using UAlbion.Core.Veldrid.Etm;
using UAlbion.Core.Visual;
using Xunit;

namespace UAlbion.Tests;

public class DungeonViewTests
{
    sealed class CameraProvider(ICamera camera) : ServiceComponent<ICameraProvider>, ICameraProvider
    {
        public ICamera Camera { get; } = camera;
    }

    /// <summary>The eastern sides of all walls were mirrored</summary>
    [Theory]
    [InlineData(8, 0, 1)] // Vertices, and where somebody looks who sees them: east, south
    [InlineData(12, 0, -1)]
    [InlineData(16, 1, 0)]
    [InlineData(20, -1, 0)]
    public void AllSidesOfAWallAreReadFromLeftToRight(int first, int lookX, int lookZ)
    {
        var right = new Vector3(-lookZ, 0, lookX);
        var corners = Cube.Vertices.AsSpan(first, 4).ToArray().Select(v => (Place: Vector3.Dot(new Vector3(v.X, v.Y, v.Z), right), v.U)).ToList();
        Assert.All(corners, c => Assert.Equal(c.Place + 0.5f, c.U));
        Assert.All(Cube.Vertices.AsSpan(first, 4).ToArray(), v => Assert.Equal(-0.5f, v.X * lookX + v.Z * lookZ));
    }

    /// <summary>Everything was drawn in both passes, in the order of the map. What is behind coloured glass must be drawn before it.</summary>
    [Fact]
    public void EveryPassDrawsItsOwnTilesAndGlassFromTheBackToTheFront()
    {
        const int size = 512;
        var palette = new SimpleTexture<uint>(null, 256, 1);
        palette.AddRegion(0, 0, 256, 1);
        var pixel = new SimpleTexture<byte>(null, "wall", 1, 1, [1], [new Region(0, 0, 1, 1, 1, 1, 0)]);
        using var tilemap = (ExtrudedTilemap)new EtmManager().CreateTilemap(new TilemapRequest
        {
            Id = new TestId(),
            TileCount = 12,
            Width = 4,
            DayPalette = new Palette(palette),
            Scale = new Vector3(size),
            HorizontalSpacing = size * Vector3.UnitX,
            VerticalSpacing = size * Vector3.UnitZ
        });

        tilemap.DefineWall(1, pixel, 0, 0, 0, true);
        int[] glass = [1, 5, 6, 9];
        for (int i = 0; i < 12; i++)
            tilemap.SetTile(i, 0, 0, 1, 0, glass.Contains(i) ? EtmTileFlags.Translucent : 0);

        var exchange = new EventExchange(new LogExchange());
        var camera = new PerspectiveCamera { Position = new Vector3(1.1f, 0, -1) * size };
        var opaque = new EtmWindow("opaque", tilemap, 12, false);
        var alpha = new EtmWindow("alpha", tilemap, 12, true);
        exchange.Attach(new CameraProvider(camera)).Attach(opaque).Attach(alpha);

        int[] Order(EtmWindow window)
        {
            exchange.Raise(new PrepareFrameEvent(), this);
            return [.. window.ActiveInstances.Data[..window.ActiveCount].ToArray().Select(x => (int)((uint)x.Flags >> 16))];
        }

        Assert.Equal([0, 2, 3, 4, 7, 8, 10, 11], Order(opaque));
        Assert.Equal([9, 6, 5, 1], Order(alpha));

        camera.Position = new Vector3(1.1f, 0, 5) * size;
        Assert.Equal([1, 6, 5, 9], Order(alpha));
        Assert.All(alpha.ActiveInstances.Data[..alpha.ActiveCount].ToArray(), x => Assert.NotEqual((DungeonTileFlags)0, x.Flags & DungeonTileFlags.Transparent));
    }

    /// <summary>Through the windows of Jirinaar and the portcullises of Kenget one sees the opposite side of the block, where nothing stands behind it</summary>
    [Fact]
    public void WallsWithHolesAreDrawnFromInsideAsWell()
    {
        var palette = new SimpleTexture<uint>(null, 256, 1);
        palette.AddRegion(0, 0, 256, 1);
        var pixel = new SimpleTexture<byte>(null, "wall", 1, 1, [1], [new Region(0, 0, 1, 1, 1, 1, 0)]);
        using var tilemap = (ExtrudedTilemap)new EtmManager().CreateTilemap(new TilemapRequest
        {
            Id = new TestId(), TileCount = 9, Width = 3, DayPalette = new Palette(palette), Scale = Vector3.One,
            HorizontalSpacing = Vector3.UnitX, VerticalSpacing = Vector3.UnitZ
        });

        tilemap.DefineWall(1, pixel, 0, 0, 0, true);
        tilemap.HasBackSides = true;
        for (int i = 0; i < 9; i++) // A window in the middle, solid walls to the north and south
            tilemap.SetTile(i, 0, 0, (byte)(i is 1 or 4 or 7 ? 1 : 0), 0, i == 4 ? EtmTileFlags.Translucent : 0);

        var exchange = new EventExchange(new LogExchange());
        var window = new EtmWindow("alpha", tilemap, 9, true);
        exchange.Attach(new CameraProvider(new PerspectiveCamera())).Attach(window);
        exchange.Raise(new PrepareFrameEvent(), this);
        var drawn = window.ActiveInstances.Data[..window.ActiveCount].ToArray().Select(x => x.Flags & DungeonTileFlags.BackMask);
        Assert.Equal([DungeonTileFlags.BackWest | DungeonTileFlags.BackEast, 0], drawn); // The inside first
    }

    sealed class TestId : Api.IAssetId
    {
        public int ToInt32() => 1;
        public uint ToUInt32() => 1;
        public string ToStringNumeric() => "1";
    }

    sealed class Palette(SimpleTexture<uint> texture) : IPalette
    {
        public uint Id => 1;
        public string Name => "Test";
        public bool IsAnimated => false;
        public IReadOnlyTexture<uint> Texture { get; } = texture;
        public System.Collections.Generic.IEnumerable<(byte, int)> AnimatedEntries => [];
    }
}
