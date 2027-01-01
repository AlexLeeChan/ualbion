using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace UAlbion.Api;

/// <summary>
/// What does the player wait for while a map is loaded? Counts what the thread that has begun does, each part without those that it contains. Nobody looks at the
/// clock before somebody has begun
/// </summary>
public static class LoadTimes
{
    static readonly Dictionary<string, long> Parts = [];
    static readonly Stack<string> Open = new();
    static int _thread;
    static long _last;

    public static void Begin()
    {
        Parts.Clear();
        Open.Clear();
        Open.Push("other");
        _thread = Environment.CurrentManagedThreadId;
        _last = Stopwatch.GetTimestamp();
    }

    /// <returns>Milliseconds of each part, the longest first</returns>
    public static IReadOnlyList<(string Name, double Ms)> End()
    {
        if (_thread != Environment.CurrentManagedThreadId)
            return [];

        Count();
        _thread = 0;
        return Parts.Select(x => (x.Key, Stopwatch.GetElapsedTime(0, x.Value).TotalMilliseconds)).OrderByDescending(x => x.Item2).ToList();
    }

    public static Part Of(string name)
    {
        if (_thread == 0 || _thread != Environment.CurrentManagedThreadId)
            return default;

        Count();
        Open.Push(name);
        return new Part(Open.Count);
    }

    static void Count()
    {
        long now = Stopwatch.GetTimestamp();
        var name = Open.Peek();
        Parts[name] = Parts.GetValueOrDefault(name) + now - _last;
        _last = now;
    }

    public readonly struct Part : IDisposable, IEquatable<Part>
    {
        public void Dispose()
        {
            if (_depth == 0 || _thread != Environment.CurrentManagedThreadId || Open.Count != _depth)
                return;

            Count();
            Open.Pop();
        }

        readonly int _depth;
        internal Part(int depth) => _depth = depth;
        public bool Equals(Part other) => _depth == other._depth;
        public override bool Equals(object obj) => obj is Part other && Equals(other);
        public override int GetHashCode() => _depth;
        public static bool operator ==(Part left, Part right) => left.Equals(right);
        public static bool operator !=(Part left, Part right) => !left.Equals(right);
    }
}
