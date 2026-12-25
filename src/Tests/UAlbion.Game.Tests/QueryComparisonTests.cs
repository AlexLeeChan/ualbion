using UAlbion.Formats;
using UAlbion.Formats.MapEvents;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>
/// The comparator backing every comparison-style query opcode (gold, rations, hour, map,
/// schedule-tick 0x1E, facing 0x0C, NPC X/Y). RE: dispatcher 0x3ca53 → FormatUtil.Compare.
/// The unusual case is <see cref="QueryOperation.NonZero"/> (immediate ignored) and the
/// default arm, which the original treats as an unconditional pass.
/// </summary>
public class QueryComparisonTests
{
    [Theory]
    [InlineData(QueryOperation.LessThan, 4, 5, true)]
    [InlineData(QueryOperation.LessThan, 5, 5, false)]
    [InlineData(QueryOperation.LessThanOrEqual, 5, 5, true)]
    [InlineData(QueryOperation.LessThanOrEqual, 6, 5, false)]
    [InlineData(QueryOperation.Equals, 5, 5, true)]
    [InlineData(QueryOperation.Equals, 4, 5, false)]
    [InlineData(QueryOperation.GreaterThanOrEqual, 5, 5, true)]
    [InlineData(QueryOperation.GreaterThanOrEqual, 4, 5, false)]
    [InlineData(QueryOperation.GreaterThan, 6, 5, true)]
    [InlineData(QueryOperation.GreaterThan, 5, 5, false)]
    public void Compare_RelationalOps(QueryOperation op, int value, int immediate, bool expected)
        => Assert.Equal(expected, FormatUtil.Compare(op, value, immediate));

    /// <summary>
    /// The numbers in the data. The first two were the wrong way round. In the original the countdown of the glowing floor in the old building of
    /// the Formers, 0, is found to be "2" 0 (seen in its memory), and a shop that opens at 8, as its sign says, is closed at hours "1" 8
    /// </summary>
    [Theory]
    [InlineData(1, true, false, false)] // <
    [InlineData(2, true, true, false)] // At most
    [InlineData(3, false, true, false)]
    [InlineData(4, false, true, true)]
    [InlineData(5, false, false, true)]
    public void Compare_NumbersOfTheData(byte number, bool below, bool equal, bool above)
    {
        var results = (FormatUtil.Compare((QueryOperation)number, 4, 5), FormatUtil.Compare((QueryOperation)number, 5, 5), FormatUtil.Compare((QueryOperation)number, 6, 5));
        Assert.Equal((below, equal, above), results);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(-3, true)]
    public void Compare_NonZero_IgnoresImmediate(int value, bool expected)
        => Assert.Equal(expected, FormatUtil.Compare(QueryOperation.NonZero, value, immediate: 999));

    [Fact]
    public void Compare_UnknownOperation_PassesUnconditionally()
        => Assert.True(FormatUtil.Compare((QueryOperation)99, value: 0, immediate: 12345));
}
