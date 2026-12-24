using System;
using System.Linq;

namespace UAlbion.Formats.Assets.Flic;

/// <summary>
/// Shows the pictures of an animation one after the other. After the last one it goes on with the first one again, so it never ends by
/// itself. Colour 0 means that a point stays as it is (FLC.C).
/// </summary>
public class FlicPlayer
{
    /// <summary>The colours from here on belong to the interface, an animation doesn't change them (Start_animation)</summary>
    public const int ChangeableColours = 192;
    const int TicksPerSecond = 60;

    readonly FlicFile _flic;
    readonly FlicFrame[] _frames;
    int _next;

    public FlicPlayer(FlicFile flic)
    {
        ArgumentNullException.ThrowIfNull(flic);
        _flic = flic;
        _frames = flic.Chunks.OfType<FlicFrame>().ToArray();
        FrameCount = Math.Min(flic.Frames, _frames.Length);
        Pixels = new byte[flic.Width * flic.Height];
    }

    public int Width => _flic.Width;
    public int Height => _flic.Height;

    /// <summary>0 where nothing has been drawn yet</summary>
    public byte[] Pixels { get; }

    /// <summary>The colours of the last picture that brought new ones, all of them. See <see cref="ChangeableColours"/></summary>
    public uint[] Palette { get; } = new uint[256];
    public bool PaletteChanged { get; private set; }

    /// <summary>How many pictures have been shown</summary>
    public int Count { get; private set; }
    public int FrameCount { get; }

    /// <summary>
    /// The file has milliseconds, the original counts sixtieths of a second and leaves out fractions of them: 67 ms become 4/60 s,
    /// 83 ms as well, 100 ms 6/60 s.
    /// </summary>
    public float FrameSeconds => GetTicks(_flic.Speed) / (float)TicksPerSecond;
    public static uint GetTicks(uint milliseconds) => Math.Max(1, milliseconds * 6 / 100);

    public void NextFrame()
    {
        PaletteChanged = false;
        if (FrameCount == 0)
            return;

        // The picture behind the last one leads from there to the first one
        bool isFirstAgain = _next == 0 && Count > 0;
        Apply(_frames[isFirstAgain && _frames.Length > FrameCount ? FrameCount : _next]);
        _next = (_next + 1) % FrameCount;
        Count++;
    }

    void Apply(FlicFrame frame)
    {
        foreach (var chunk in frame.SubChunks)
        {
            switch (chunk)
            {
                case Palette8Chunk palette:
                    palette.GetEffectivePalette(Palette).CopyTo(Palette, 0);
                    PaletteChanged = true;
                    break;
                case CopyChunk copy: Draw(copy.PixelData); break;
                case FullByteOrientedRleChunk rle: Draw(rle.PixelData); break;
                case DeltaFlcChunk delta: delta.Apply(Pixels, _flic.Width); break;
            }
        }
    }

    void Draw(ReadOnlySpan<byte> picture)
    {
        int count = Math.Min(picture.Length, Pixels.Length);
        for (int i = 0; i < count; i++)
            if (picture[i] != 0)
                Pixels[i] = picture[i];
    }
}
