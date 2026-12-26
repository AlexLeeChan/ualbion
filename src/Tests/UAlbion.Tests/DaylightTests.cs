using System;
using System.Linq;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The hours of the day, compared with the original on maps 217 and 235 at night</summary>
public class DaylightTests
{
    [Fact]
    public void HoursTest() // Get_target_map_blending_percentage
    {
        int[] expected = [50, 50, 50, 50, 75, 100, 125, 150, 175, 200, 200, 200, 200, 200, 200, 200, 200, 175, 150, 125, 100, 75, 50, 50];
        Assert.Equal(expected, Enumerable.Range(0, 24).Select(Daylight.At));
    }

    [Theory]
    [InlineData(200, true, 0)]
    [InlineData(150, true, 0.5f)]
    [InlineData(100, true, 1)]
    [InlineData(75, true, 1.25f)]
    [InlineData(50, true, 1.5f)]
    [InlineData(200, false, 0)]
    [InlineData(150, false, 0)] // Nothing changes before the light goes
    [InlineData(100, false, 0)]
    [InlineData(50, false, 1.5f)]
    public void BlendTest(int daylight, bool hasNightColours, float expected) => Assert.Equal(expected, Daylight.Blend(daylight, hasNightColours), 3);

    static void SetHour(HeadlessGame game, int hour, int minute = 30) =>
        game.Do(new SetTimeEvent { Time = game.State.Time.Date.AddDays(1).AddHours(hour).AddMinutes(minute) });

    [GameDataTheory]
    [InlineData("Map.UmajoKenta 25 3", 0, 1.5f, Base.Palette.BelovenoNight)] // Once in the colours of the night of the green islands, and its walls as bright as by day
    [InlineData("Map.UmajoKenta 25 3", 12, 0, Base.Palette.BelovenoNight)]
    [InlineData("Map.Beloveno 42 55", 21, 1.25f, Base.Palette.BelovenoNight)]
    [InlineData("Map.Umajo3 72 210", 23, 1.5f, Base.Palette.DesertNight)]
    [InlineData("Map.Umajo3 72 210", 18, 0.5f, Base.Palette.DesertNight)]
    [InlineData("Map.UmajoCave 19 18", 0, 0, null)]
    [InlineData("Map.MinersGuild 11 49", 0, 0, null)]
    public void NightOfAMapTest(string place, int hour, float blend, Base.Palette? night)
    {
        var (game, _) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        SetHour(game, hour);
        game.Do("teleport " + place);
        var palettes = game.Exchange.Resolve<IPaletteManager>();

        Assert.Equal(blend, palettes.Blend, 3);
        Assert.Equal(night is { } id ? game.Assets.LoadPalette(id).Id : null, palettes.Night?.Id);
        if (palettes.Night != null) // What moves by day moves by night, otherwise the shaders mix wrong rows
            Assert.Equal(palettes.Day.AnimatedEntries, palettes.Night.AnimatedEntries);
    }

    /// <summary>Whoever watches it in the open sees it change little by little, but nobody who has slept until then</summary>
    [GameDataFact]
    public void DuskTest()
    {
        var (game, _) = SoundTestGame.Start("Map.TorontoBegin 31 76");
        SetHour(game, 17, 59);
        game.Do("teleport Map.Umajo3 72 210");
        var palettes = game.Exchange.Resolve<IPaletteManager>();
        Assert.Equal(0.25f, palettes.Blend, 3);

        game.Exchange.Raise(new StartClockEvent(), null);
        var seen = new System.Collections.Generic.HashSet<float>();
        for (int i = 0; i < 4000 && palettes.Blend < 0.5f; i++)
        {
            game.Run(0.05f);
            seen.Add(MathF.Round(palettes.Blend, 2));
        }

        Assert.Equal(0.5f, palettes.Blend, 3);
        Assert.Subset(new System.Collections.Generic.HashSet<float> { .25f, .33f, .41f, .49f, .5f }, seen);
        Assert.Contains(.33f, seen);

        game.Exchange.Raise(new StopClockEvent(), null);
        game.Do(new ModifyHoursEvent(NumericOperation.AddAmount, 5));
        Assert.Equal(1.5f, palettes.Blend, 3);
    }
}
