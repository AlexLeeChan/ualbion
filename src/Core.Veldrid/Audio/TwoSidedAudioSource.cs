using System;
using System.Numerics;
using Silk.NET.OpenAL;

namespace UAlbion.Core.Veldrid.Audio;

/// <summary>
/// Plays a sound with one channel, with a loudness of its own for each side. A single source at a place would have to follow the law of the
/// library for what is heard on which side.
/// </summary>
public sealed class TwoSidedAudioSource : IDisposable
{
    readonly AL _al;
    readonly uint[] _sources = new uint[2];
    bool _disposed;

    internal TwoSidedAudioSource(AL al, AudioBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        _al = al;
        for (int side = 0; side < 2; side++)
        {
            uint source = _al.GenSource();
            _sources[side] = source;
            _al.SetSourceProperty(source, SourceInteger.Buffer, buffer.Buffer);
            _al.SetSourceProperty(source, SourceBoolean.SourceRelative, true);
            _al.SetSourceProperty(source, SourceFloat.RolloffFactor, 0);
            _al.SetSourceProperty(source, SourceVector3.Position, side == 0 ? -1 : 1, 0, 0);
        }

        _al.Check();
    }

    public void SetVolume(float left, float right)
    {
        _al.SetSourceProperty(_sources[0], SourceFloat.Gain, left);
        _al.SetSourceProperty(_sources[1], SourceFloat.Gain, right);
        _al.Check();
    }

    public float Pitch
    {
        set
        {
            foreach (var source in _sources)
                _al.SetSourceProperty(source, SourceFloat.Pitch, value);
            _al.Check();
        }
    }

    public bool Looping
    {
        set
        {
            foreach (var source in _sources)
                _al.SetSourceProperty(source, SourceBoolean.Looping, value);
            _al.Check();
        }
    }

    public bool IsPlaying
    {
        get
        {
            _al.GetSourceProperty(_sources[0], GetSourceInteger.SourceState, out int state);
            return (SourceState)state == SourceState.Playing;
        }
    }

    public unsafe void Play() // Both at the same moment
    {
        fixed (uint* sources = _sources)
            _al.SourcePlay(2, sources);
        _al.Check();
    }

    public unsafe void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        fixed (uint* sources = _sources)
        {
            _al.SourceStop(2, sources);
            _al.DeleteSources(2, sources);
        }

        _al.Check();
    }
}
