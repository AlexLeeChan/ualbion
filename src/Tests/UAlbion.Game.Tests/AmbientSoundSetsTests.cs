using UAlbion.Game.Audio;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>Locks the RE'd ambient sound-set table (RE 6 @0x13db10) against transcription drift.</summary>
public class AmbientSoundSetsTests
{
    [Fact]
    public void SilentSetsHaveNothing()
    {
        foreach (int set in new[] { 0, 7, 8, 10 })
            Assert.False(AmbientSoundSets.HasAny(set));
    }

    [Fact]
    public void AmbientLoops_AreOnSlot0_ForSets2_4_5_12()
    {
        Assert.Equal(11, AmbientSoundSets.Get(2, AmbientSoundSets.SlotAmbient).SampleId);
        Assert.Equal(151, AmbientSoundSets.Get(4, AmbientSoundSets.SlotAmbient).SampleId);
        Assert.Equal(11, AmbientSoundSets.Get(5, AmbientSoundSets.SlotAmbient).SampleId);
        Assert.Equal(160, AmbientSoundSets.Get(12, AmbientSoundSets.SlotAmbient).SampleId);
    }

    [Theory]
    [InlineData(4, AmbientSoundSets.SlotAmbient, 100, 50, 100, 20000)] // An insect that never stops
    [InlineData(3, AmbientSoundSets.SlotMovement, 75, 75, 25, 0)] // Animals and bards only make a sound now and then
    [InlineData(12, AmbientSoundSets.SlotAmbient, 100, 100, 50, 0)]
    [InlineData(1, AmbientSoundSets.SlotChaseAlert, 100, 100, 0, 0)] // Once, when they discover the party
    public void ValuesTest(int set, int slot, int priority, int volume, int probability, int frequency)
    {
        var e = AmbientSoundSets.Get(set, slot);
        Assert.Equal((priority, volume, probability, frequency), (e.Priority, e.Volume, e.Probability, e.Frequency));
    }

    [Fact]
    public void OutOfRange_ReturnsEmpty()
    {
        Assert.True(AmbientSoundSets.Get(99, 0).IsEmpty);
        Assert.True(AmbientSoundSets.Get(2, 9).IsEmpty);
    }
}
