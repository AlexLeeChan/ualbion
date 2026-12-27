using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Ids;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>How the map of a dungeon moves under the pointer, without the data of the game and without a window</summary>
[Collection(GameDataCollection.Name)] // The numbers of the pictures exist only once
public class AutomapScreenTests
{
    sealed class Automapper : IAutomapper
    {
        public List<(int X, int Y, int Time)> Drawn { get; } = [];
        public AutomapPicture Compose(int viewWidth)
        {
            var map = new AutomapPicture(60, 60, 110, Width = viewWidth);
            if (Point is var (x, y))
                map.SetSymbol(x, y, AutomapSymbol.GotoPoint);
            return map;
        }

        public (int X, int Y)? Point { get; set; }
        public List<(int X, int Y)> Travelled { get; } = [];
        public int Width { get; private set; }
        public void Draw(AutomapPicture map, Span<uint> target, int width, int height, (int X, int Y) scroll, int time) => Drawn.Add((scroll.X, scroll.Y, time));
        public PaletteId PaletteId => PaletteId.None;
        public (int X, int Y) PartyTile => (30, 30);
        public IText Describe(AutomapSymbol symbol, int x, int y) => null;
        public bool Travel(int x, int y)
        {
            Travelled.Add((x, y));
            return false;
        }
    }

    static readonly Vector2 Middle = new(180, 100);
    static readonly Vector2 LowerEdge = new(180, 191.5f); // 15.5 rows within the zone, so many pixels for each step

    readonly EventExchange _exchange = new();
    readonly Automapper _automapper = new();
    readonly AutomapScreen _screen = new();

    public AutomapScreenTests()
    {
        AssetMapping.Global.Clear().RegisterAssetType(typeof(Base.CoreGfx), AssetType.CoreGfx);
        _exchange.Register<IAutomapper>(_automapper);
        _exchange.Attach(_screen);
    }

    // The interface asks in every frame what is below the pointer. Nothing tells that it has moved
    int Play(Vector2 pointer, float seconds, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            _screen.Selection(new Rectangle(0, 0, AutomapPicture.ScreenWidth, AutomapPicture.ScreenHeight), 1, new SelectionContext { UiPosition = pointer, Selections = [] });
            _exchange.Raise(new EngineUpdateEvent(seconds), null);
        }

        return _automapper.Drawn[^1].Y;
    }

    [Theory]
    [InlineData(1 / 60f, 6)]
    [InlineData(1 / 120f, 12)]
    [InlineData(1 / 30f, 3)]
    public void ItGoesSixtyStepsPerSecondAlsoWhenThePointerRests(float seconds, int frames)
    {
        int before = Play(Middle, seconds, 1);
        Assert.InRange(Play(LowerEdge, seconds, frames) - before, 92, 94);
    }

    /// <summary>The original goes one step with each picture. A picture that takes long makes it slow, it doesn't jump</summary>
    [Fact]
    public void ALongFrameDoesNotMakeItJump()
    {
        int before = Play(Middle, 1 / 60f, 1);
        Assert.InRange(Play(LowerEdge, 2, 1) - before, 45, 47); // As in 50 ms
    }

    /// <summary>In a wide window more of the map is seen. It scrolls at the edges of the window, and one hits what one sees</summary>
    [Theory]
    [InlineData(1920, 1080, 34)]
    [InlineData(2560, 1080, 105)]
    [InlineData(1440, 960, 0)]
    public void TheMapGoesUpToTheEdgesOfTheWindow(int width, int height, int margin)
    {
        var window = new GameWindow(1, 1, 360, 240);
        _exchange.Attach(window);
        window.ResizeWindow(width, height); // While the map is open
        Play(Middle, 1 / 60f, 1);
        int view = 360 + 2 * margin;
        Assert.Equal(view, _automapper.Width);
        var (left, top, _) = _automapper.Drawn[^1];
        Assert.InRange(left + view / 2, (29 + (72 - 60) / 2) * 8 - 8, (29 + (72 - 60) / 2) * 8 + 8); // The party is in the middle. The parchment has 72 x 68 fields
        Play(new Vector2(20 - margin, 100), 1 / 60f, 6);
        Assert.Equal((left, top), (_automapper.Drawn[^1].X, _automapper.Drawn[^1].Y));
        Play(new Vector2(1 - margin, 100), 1 / 60f, 2);
        Assert.Equal((left = Math.Max(0, left - 30), top), (_automapper.Drawn[^1].X, _automapper.Drawn[^1].Y));
        Play(new Vector2(359 + margin, 100), 1 / 60f, 2);
        Assert.Equal((Math.Min(72 * 8 - view, left + 30), top), (_automapper.Drawn[^1].X, _automapper.Drawn[^1].Y));
        Play(new Vector2(359 + margin, 100), 1 / 60f, 600);
        Assert.Equal(72 * 8 - view, _automapper.Drawn[^1].X); // The end of the parchment is at the end of the window
    }

    /// <summary>One hits what one sees, also in the part of the map that only a wide window shows</summary>
    [Theory]
    [InlineData(1920, 1080, 34)]
    [InlineData(2560, 1080, 105)]
    public void PointsBesideTheOldAreaCanBeClicked(int width, int height, int margin)
    {
        var window = new GameWindow(1, 1, 360, 240);
        _exchange.Attach(window);
        window.ResizeWindow(width, height);
        Play(Middle, 1 / 60f, 1);
        var (left, top, _) = _automapper.Drawn[^1];
        foreach (var x in (float[])[-margin / 2f, 180, 360 + margin / 2f])
        {
            // The parchment has a rim of 6 fields to the left and of 4 above
            var pointer = new Vector2(x, 100);
            _automapper.Point = ((int)(left + margin + x) / 8 - 6 + 1, (int)(top + 100) / 8 - 4 + 1);
            _screen.Remove();
            _exchange.Attach(_screen);
            Play(pointer, 1 / 60f, 1);
            var context = new SelectionContext { UiPosition = pointer, Selections = [] };
            _screen.Selection(new Rectangle(0, 0, AutomapPicture.ScreenWidth, AutomapPicture.ScreenHeight), 1, context);
            Assert.Contains(context.Selections, s => ReferenceEquals(s.Target, _screen)); // Otherwise nobody gets the click
            _automapper.Travelled.Clear();
            _exchange.Raise(new UiLeftClickEvent(), null);
            Assert.Equal([_automapper.Point.Value], _automapper.Travelled);
        }
    }

    /// <summary>In a wide window the pointer can be beside the map, in the full screen at the very edge. That is as if it were at the edge of the map</summary>
    [Theory]
    [InlineData(-60, 100, -96, 0)]
    [InlineData(420, 100, 96, 0)]
    [InlineData(-60, -30, -96, -96)]
    [InlineData(180, 200, 0, 0)] // The status bar
    [InlineData(-60, 200, 0, 0)]
    public void BesideTheMapCountsAsItsEdge(float x, float y, int right, int down)
    {
        Play(Middle, 1 / 60f, 1);
        var (left, top, _) = _automapper.Drawn[^1];
        Play(new Vector2(x, y), 1 / 60f, 6);
        Assert.Equal((right, down), (_automapper.Drawn[^1].X - left, _automapper.Drawn[^1].Y - top));
    }

    [Fact]
    public void TheSymbolsMoveTenTimesPerSecond()
    {
        Play(Middle, 1 / 60f, 121);
        Assert.InRange(_automapper.Drawn.Count, 20, 22); // Only drawn when something is different
        Assert.Equal(_automapper.Drawn.Count, _automapper.Drawn.Select(x => x.Time).Distinct().Count());
    }
}
