using System;
using System.Numerics;
using System.Threading;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Formats;
using UAlbion.Formats.Assets.HdVideo;
using UAlbion.Formats.Ids;

namespace UAlbion.Game;

/// <summary>
/// The HD pictures that are shown instead of those of an original film while that runs as always: it alone knows the time, the sound, the colours and which points are empty. So it
/// can be switched at any moment, and whatever is wrong here only means that the original is seen. A thread of its own decodes a few pictures ahead. The game never waits for it,
/// except once for the first one, and not longer than that is shown
/// </summary>
public sealed class HdVideo : IDisposable
{
    const int Ahead = 4; // Pictures, the one that is shown included. Each has 3 to 6 MB
    const int MostBehind = 250; // Milliseconds. Then that of the original is better than an old one, but for a moment the change would only flicker

    sealed class Slot
    {
        public int Picture = -1; // Or the one that it will have
        public bool IsReady;
        public uint[] Pixels;
    }

    readonly IModApplier _mods;
    readonly IPictureDecoder _decoder;
    readonly VideoId _id;
    readonly HdVideoFile _file;
    readonly bool _isEndless;
    readonly Func<long> _clock;
    readonly object _sync = new();
    readonly Slot[] _slots = new Slot[Ahead];
    readonly Thread _thread;
    int _wanted;
    bool _isOver;
    volatile string _fault;
    int _shown = -1;
    long _shownUntil;
    bool _isVisible;

    HdVideo(IModApplier mods, IPictureDecoder decoder, VideoId id, HdVideoFile file, bool isEndless, Func<long> clock)
    {
        (_mods, _decoder, _id, _file, _isEndless, _clock) = (mods, decoder, id, file, isEndless, clock ?? (() => Environment.TickCount64));
        for (int i = 0; i < _slots.Length; i++)
            _slots[i] = new Slot();

        Texture = new SimpleTexture<uint>(id, $"V:{id}:HD", file.Width, file.Height);
        _thread = new Thread(Work) { IsBackground = true, Name = $"HD {id}", Priority = ThreadPriority.AboveNormal }; // Ten milliseconds of a tenth of a second, and before all that is read for later
        _thread.Start();
    }

    /// <param name="isEndless">Behind the last picture comes the first one again</param>
    /// <param name="clock">In milliseconds, for tests</param>
    /// <returns>Null if there are no HD pictures for exactly this original</returns>
    public static HdVideo Open(IModApplier mods, IPictureDecoder decoder, VideoId id, ReadOnlySpan<byte> digest, int width, int height, int count, bool isEndless, Func<long> clock = null)
    {
        if (mods == null || decoder == null || digest.IsEmpty || mods.OpenHdVideo(id, digest) is not { } file)
            return null;

        if ((file.OriginalWidth, file.OriginalHeight, file.Count) == (width, height, count))
            return new HdVideo(mods, decoder, id, file, isEndless, clock);

        file.Dispose();
        mods.NoteDamagedVideo(id, $"has {file.Count} pictures for {file.OriginalWidth}x{file.OriginalHeight} points, and not {count} for {width}x{height}");
        return null;
    }

    public SimpleTexture<uint> Texture { get; }

    /// <summary>How many points there are for one of the original, in both directions</summary>
    public int Scale => _file.Scale;

    /// <summary>
    /// Call it with every picture of the game: what wasn't ready at first is shown as soon as it is there.
    /// </summary>
    /// <param name="picture">The one that the original shows now</param>
    /// <param name="original">Its points, 0 where there is nothing. Empty if it has no holes</param>
    /// <param name="longestWait">The game stands still meanwhile</param>
    /// <returns>Whether the texture is to be seen now, and not the original</returns>
    public bool Show(int picture, ReadOnlySpan<byte> original, TimeSpan longestWait = default)
    {
        if (picture == _shown && _fault == null)
        {
            _shownUntil = _clock() + MostBehind;
            return _isVisible = true;
        }

        if (_fault == null && Find(picture, longestWait) is { } slot)
        {
            slot.Pixels.CopyTo(Texture.MutablePixelData);
            if (!original.IsEmpty)
                CutHoles(original, _file.OriginalWidth, _file.OriginalHeight, Scale, Texture.MutablePixelData);
            (_shown, _shownUntil) = (picture, _clock() + MostBehind);
            return _isVisible = true;
        }

        if (_fault != null)
            return _isVisible = false;

        return _isVisible = _isVisible && _clock() < _shownUntil;
    }

    /// <summary>The original has something else in this place now. The next ones are made ready all the same</summary>
    public void Skip(int picture)
    {
        Find(picture, default);
        (_shown, _isVisible) = (-1, false);
    }

    Slot Find(int picture, TimeSpan longestWait)
    {
        long end = Environment.TickCount64 + (long)longestWait.TotalMilliseconds;
        lock (_sync)
        {
            _wanted = picture;
            Monitor.PulseAll(_sync);
            while (true)
            {
                foreach (var slot in _slots)
                    if (slot.IsReady && slot.Picture == picture)
                        return slot; // Stays as it is until another one is wanted, and that only happens on this thread

                long left = end - Environment.TickCount64;
                if (_fault != null || left <= 0 || !Monitor.Wait(_sync, (int)left))
                    return null;
            }
        }
    }

    bool IsWanted(int picture)
    {
        int distance = picture - _wanted;
        if (distance < 0 && _isEndless)
            distance += _file.Count;
        return picture >= 0 && distance is >= 0 and < Ahead;
    }

    /// <summary>The next one that isn't there, and a place for it. Null if there is nothing to do</summary>
    Slot FindWork()
    {
        for (int i = 0; i < Math.Min(Ahead, _file.Count); i++)
        {
            int picture = _wanted + i;
            if (picture >= _file.Count)
            {
                if (!_isEndless) return null;
                picture %= _file.Count;
            }

            if (Array.Exists(_slots, x => x.Picture == picture))
                continue;

            var slot = Array.Find(_slots, x => !IsWanted(x.Picture));
            if (slot != null)
                (slot.Picture, slot.IsReady) = (picture, false);
            return slot;
        }

        return null;
    }

    void Work()
    {
        byte[] jpeg = null;
        try
        {
            while (true)
            {
                Slot slot = null;
                lock (_sync)
                {
                    while (!_isOver && (slot = FindWork()) == null)
                        Monitor.Wait(_sync);
                    if (_isOver)
                        return;
                }

                string fault = null;
                try
                {
                    slot.Pixels ??= new uint[_file.Width * _file.Height];
                    int length = _file.Read(slot.Picture, ref jpeg);
                    _decoder.DecodeJpeg(jpeg, length, _file.Width, _file.Height, slot.Pixels);
                }
#pragma warning disable CA1031 // Whatever is wrong with the file, the film goes on without it
                catch (Exception e)
#pragma warning restore CA1031
                {
                    fault = $"is damaged, picture {slot.Picture} can't be read: {e.Message}";
                    _mods.NoteDamagedVideo(_id, fault); // From here, the film may be over already
                }

                lock (_sync)
                {
                    slot.IsReady = fault == null;
                    _fault = fault;
                    Monitor.PulseAll(_sync);
                    if (fault != null)
                        return;
                }
            }
        }
        finally
        {
            _file.Dispose();
        }
    }

    /// <summary>
    /// What is below an animation is seen where it has colour 0, as in the original. Between that and the rest the edge is a straight line from point to point, and soft
    /// </summary>
    public static void CutHoles(ReadOnlySpan<byte> original, int width, int height, int scale, Span<uint> target)
    {
        if (original.IndexOf((byte)0) < 0)
            return;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int at = y * width + x;
                (int left, int right) = (x > 0 ? -1 : 0, x < width - 1 ? 1 : 0);
                (int up, int down) = (y > 0 ? -width : 0, y < height - 1 ? width : 0);
                int full = 0;
                foreach (int row in (ReadOnlySpan<int>)[at + up, at, at + down])
                    foreach (int i in (ReadOnlySpan<int>)[row + left, row, row + right])
                        if (original[i] != 0)
                            full++;

                if (full == 9)
                    continue;

                for (int v = 0; v < scale; v++)
                {
                    var line = target.Slice((y * scale + v) * width * scale + x * scale, scale);
                    if (full == 0)
                    {
                        foreach (ref uint point in line) point &= 0xffffff;
                        continue;
                    }

                    // Between the middles of the points
                    float fy = (v + .5f) / scale - .5f;
                    int next = fy < 0 ? up : down;
                    fy = Math.Abs(fy);
                    for (int u = 0; u < scale; u++)
                    {
                        float fx = (u + .5f) / scale - .5f;
                        int side = fx < 0 ? left : right;
                        fx = Math.Abs(fx);
                        float here = Full(original, at) * (1 - fx) + Full(original, at + side) * fx;
                        float there = Full(original, at + next) * (1 - fx) + Full(original, at + next + side) * fx;
                        float cover = Math.Clamp((here * (1 - fy) + there * fy - .5f) * scale * .7f + .5f, 0, 1); // Soft over about one and a half points
                        line[u] = line[u] & 0xffffff | (uint)(cover * 255 + .5f) << 24;
                    }
                }
            }
        }
    }

    static float Full(ReadOnlySpan<byte> original, int at) => original[at] != 0 ? 1 : 0;

    /// <summary>A rectangle of the original as a part of the texture</summary>
    public void Crop(Rectangle visible) =>
        Texture.AddRegion(new Vector2(visible.X, visible.Y) * Scale, new Vector2(visible.Width, visible.Height) * Scale, 0);

    public void Dispose()
    {
        lock (_sync)
        {
            _isOver = true;
            Monitor.PulseAll(_sync);
        }
    }
}
