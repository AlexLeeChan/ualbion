using System;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Core;
using UAlbion.Core.Veldrid.Audio;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The only test that needs OpenAL. It uses the output without a sound device, so nothing can be heard</summary>
public class AudioStreamTests
{
    sealed class Silence : IAudioGenerator
    {
        public int Count { get; private set; }
        public int FillBuffer(Span<short> buffer)
        {
            Count++;
            buffer.Clear();
            return buffer.Length;
        }
    }

    /// <summary>On a busy PC the next part of a song can come too late. The game used to stand still forever then.</summary>
    [Fact]
    public void LateStreamGoesOnTest()
    {
        Environment.SetEnvironmentVariable("ALSOFT_DRIVERS", "null");
        AudioDevice device;
        try { device = new AudioDevice(); }
        catch (Exception e) when (e.GetType().Name is "AudioException" or "DllNotFoundException") { return; }

        var generator = new Silence();
        var source = device.CreateStreamingSource(generator);
        source.Play();
        Thread.Sleep(1000); // Longer than everything that was prepared
        Assert.Equal(0, source.BuffersQueued - source.BuffersProcessed);

        int before = generator.Count;
        Assert.True(Task.Run(source.CycleBuffers).Wait(5000), "Doesn't come back");
        Assert.Equal(source.BuffersQueued, generator.Count - before);
        Thread.Sleep(50);
        Assert.Equal(0, source.BuffersProcessed); // Plays again
        source.Dispose();
        device.Dispose();
    }
}
