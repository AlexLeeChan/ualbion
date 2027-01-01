using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Api;
using UAlbion.Api.Visual;

namespace UAlbion.Core.Textures;

public class CompositedTexture : IReadOnlyTexture<uint>
{
    const int LayerLimit = 512;

    readonly List<LogicalSubImage> _logicalSubImages = [];
    readonly Dictionary<LayerKey, int> _layerLookup = [];
    readonly List<Vector2> _layerSizes = [];
    IPalette _palette;
    bool _isMetadataDirty = true;

    // The alpha value of a pixel also tells what it is. The shader has to know it, and draws all of them the same (ExtrudedTileMapSF)
    const uint Solid = 0xff000000;
    const uint Steady = 0xfc000000; // 252, the same at any hour
    const uint Luminous = 0xfa000000; // 250, that as well, and at any distance, see DepthShading
    const uint MarkOffset = 0x01000000; // One less for the marked parts, see AddTexture

    /// <summary>Pixels with palette entries from here on are marked as luminous</summary>
    public int FirstLuminousIndex { get; set; } = 256;
    const int FirstSteadyIndex = 192; // Colours of the interface, the same at any hour
    ArrayTexture<uint> _texture;
    int _formerVersions;
    int _width;
    int _height;

    public CompositedTexture(IAssetId id, string name, IPalette palette)
    {
        Id = id;
        Name = name;
        Palette = palette ?? throw new ArgumentNullException(nameof(palette));

        // Add empty texture for disabled walls/ceilings etc
        _logicalSubImages.Add(new LogicalSubImage(0) { W = 1, H = 1, Frames = 1 });
    }

    ArrayTexture<uint> Texture { get { Rebuild(); return _texture; } }
    public IAssetId Id { get; }
    public string Name { get; }
    public int Width { get { Rebuild(); return _width; } private set => _width = value; } 
    public int Height { get { Rebuild(); return _height; } private set => _height = value; }
    public int ArrayLayers => Texture.ArrayLayers;
    public int SizeInBytes => Texture.SizeInBytes;
    public int Version => Texture.Version + _formerVersions; // Always grows, also when the picture was replaced by one of another size

    public IReadOnlyList<Region> Regions => Texture.Regions;
    public ReadOnlySpan<uint> PixelData => Texture.PixelData;

    public IPalette Palette
    {
        get => _palette;
        set
        {
            if (_palette == value) return;
            bool isSame = _palette?.Texture is { } old && value?.Texture is { } next && old.Height == next.Height && old.PixelData.SequenceEqual(next.PixelData); // Read once more, e.g. when the party comes back to a map
            _palette = value;
            if (isSame) return;
            _isMetadataDirty = true;
        }
    }

    public ReadOnlyImageBuffer<uint> GetRegionBuffer(Region region) => Texture.GetRegionBuffer(region);
    public ReadOnlyImageBuffer<uint> GetRegionBuffer(int i) => Texture.GetRegionBuffer(i);
    public ReadOnlyImageBuffer<uint> GetLayerBuffer(int i) => Texture.GetLayerBuffer(i);

    public int GetFrameCountForLogicalId(int logicalId)
    {
        Rebuild();
        return logicalId >= _logicalSubImages.Count ? 1 : _logicalSubImages[logicalId].Frames;
    }

    public int GetSubImageAtTime(int logicalId, int tick, bool backAndForth)
    {
        Rebuild();

        if (logicalId >= _logicalSubImages.Count)
            return 0;

        var logicalImage = _logicalSubImages[logicalId];
        int frame;
        if (backAndForth && logicalImage.Frames > 2)
        {
            int maxFrame = logicalImage.Frames - 1;
            frame = tick % (2 * maxFrame) - maxFrame;
            frame = Math.Abs(frame);
        }
        else frame = tick % logicalImage.Frames;

        return _layerLookup.GetValueOrDefault(new LayerKey(logicalId, frame), 0);
    }

    /// <summary>
    /// Add a component to a logical image. Position and size are in logical pixels (those of the original graphics),
    /// so a component that has been replaced by a larger picture needs no special treatment by the caller.
    /// The pixels of a marked component can be told from the others by the shader.
    /// </summary>
    public void AddTexture(
        int logicalId,
        ITexture texture,
        int x,
        int y,
        byte? transparentColor,
        bool isAlphaTested,
        int? w = null,
        int? h = null,
        byte alpha = 255,
        int[] regions = null,
        byte? tint = null,
        bool isMarked = false)
    {
        if (logicalId == 0)
            throw new InvalidOperationException("Logical Subimage Index 0 is reserved for a blank / transparent state");

        if (texture == null) // Will just end up using layer 0
            return;

        while (_logicalSubImages.Count <= logicalId)
            _logicalSubImages.Add(new LogicalSubImage(logicalId));

        var lsi = _logicalSubImages[logicalId];
        lsi.IsAlphaTested = isAlphaTested;
        lsi.Tint = tint ?? lsi.Tint;
        lsi.Components.Add(new SubImageComponent
        {
            Texture = texture,
            X = x,
            Y = y,
            W = w,
            H = h,
            Alpha = alpha,
            Regions = regions,
            TransparentColor = transparentColor,
            IsMarked = isMarked
        });

        _isMetadataDirty = true;
    }

    /// <summary>Puts it together now, and not when somebody asks for it. For another thread, as long as nobody else has it</summary>
    /// <param name="token">Nobody wants it any more. It ends before the next layer, and whoever asks for the picture after all gets a whole one</param>
    public void Prepare(CancellationToken token = default) => Rebuild(1, token); // Its caller has several threads already

    public void RebuildAll() // Just for unit tests
    {
        _isMetadataDirty = true;
        Rebuild();
    }

    static int ThreadCount => Math.Clamp(Environment.ProcessorCount / 2, 1, 8); // Somebody waits

    void Rebuild(int threads = 0, CancellationToken token = default)
    {
        using var _ = PerfTracker.FrameEvent("6.1.2.1 Rebuild MultiTextures");
        if (!_isMetadataDirty)
            return;

        using var part = LoadTimes.Of("walls and floors");
        bool isWhole = false;
        try
        {
            RebuildAll(threads == 0 ? ThreadCount : threads, token);
            isWhole = true;
        }
        finally { _isMetadataDirty |= !isWhole; }
    }

    void RebuildAll(int threads, CancellationToken token)
    {
        RebuildLayout();

        if (_texture == null || _texture.Width != Width || _texture.Height != Height || _texture.ArrayLayers != _layerSizes.Count)
        {
            _formerVersions += _texture == null ? 0 : _texture.Version + 1;
            _texture = new ArrayTexture<uint>(Id, Name, Width, Height, _layerSizes.Count);
        }

        // Each has a layer of its own, so nobody gets in the way of another
        var palette = Palette.Texture;
        var layers = _logicalSubImages.SelectMany(x => Enumerable.Range(0, x.Frames).Select(i => (Image: x, Frame: i))).Where(x => _layerLookup.ContainsKey(new LayerKey(x.Image.Id, x.Frame))).ToList();
        void rebuild((LogicalSubImage Image, int Frame) x)
        {
            var (lsi, i) = x;
            Span<uint> toBuffer = _texture.GetMutableLayerBuffer(_layerLookup[new LayerKey(lsi.Id, i)]).Buffer;
            uint empty = lsi.IsAlphaTested ? 0 : 0xff000000;
            if (lsi.Tint is { } tint) // Coloured glass
                empty = palette.GetRegionBuffer(i % palette.Height).Buffer[tint] & 0xffffff | 0x80000000;
            toBuffer.Fill(empty);
            RebuildLayer(lsi, i, toBuffer, palette, empty);
        }

        if (threads > 1)
            Parallel.ForEach(layers, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = token }, rebuild);
        else
            foreach (var layer in layers)
            {
                token.ThrowIfCancellationRequested();
                rebuild(layer);
            }

        // Only correct for all sub-images when they share one scale. The ones that do not are only used through texture coordinates.
        TextureScale.Set(this, _logicalSubImages.Max(x => x.Scale));

        for (int i = 0; i < _layerSizes.Count; i++)
            _texture.AddRegion(Vector2.Zero, _layerSizes[i], i);
    }

    void RebuildLayout()
    {
        _isMetadataDirty = false;
        _layerLookup.Clear();
        _layerSizes.Clear();

        foreach (var lsi in _logicalSubImages)
        {
            lsi.W = 1;
            lsi.H = 1;
            lsi.Scale = 1;
            long frames = 1;

            foreach (var component in lsi.Components)
                if (component.Texture != null)
                    lsi.Scale = (int)ApiUtil.Lcm(lsi.Scale, ScaleOf(component.Texture));

            foreach (var component in lsi.Components)
            {
                if (component.Texture == null)
                    continue;

                var size = component.Texture.Regions[0].Size * (lsi.Scale / ScaleOf(component.Texture));
                if (component.W.HasValue) size.X = component.W.Value * lsi.Scale;
                if (component.H.HasValue) size.Y = component.H.Value * lsi.Scale;

                lsi.W = Math.Max(lsi.W, component.X * lsi.Scale + (int)size.X);
                lsi.H = Math.Max(lsi.H, component.Y * lsi.Scale + (int)size.Y);

                int componentFrameCount = component.Regions?.Length ?? component.Texture.Regions.Count;
                frames = ApiUtil.Lcm(frames, componentFrameCount);
                var colours = PaletteIndices(component.Texture);
                if (colours != null)
                {
                    long paletteFrames = BlitUtil.CalculatePalettePeriod(colours, Palette);
                    frames = ApiUtil.Lcm(frames, paletteFrames);
                }
            }

            lsi.Frames = (int)frames;
            for (int i = 0; i < lsi.Frames; i++)
            {
                _layerLookup[new LayerKey(lsi.Id, i)] = _layerSizes.Count;
                _layerSizes.Add(new Vector2(lsi.W, lsi.H));
            }

            if (Width < lsi.W)
                Width = lsi.W;
            if (Height < lsi.H)
                Height = lsi.H;
        }

        if (_layerSizes.Count > LayerLimit)
        {
            ApiUtil.Assert($"Too many textures added to multi-texture: {_layerSizes.Count}");
            _layerSizes.RemoveRange(LayerLimit, _layerSizes.Count-LayerLimit);
            foreach (var key in _layerLookup.Keys.ToArray())
                if (_layerLookup[key] >= LayerLimit)
                    _layerLookup.Remove(key);
        }

        // Make sure that there's always multiple layers to stop OpenGL complaining about
        // being given a regular texture when it was expecting an array texture.
        if (_layerSizes.Count < 2)
            _layerSizes.Add(new Vector2(1, 1));
    }

    static int ScaleOf(ITexture texture) => Math.Max(1, (int)MathF.Round(TextureScale.Get(texture)));

    static ISet<byte> PaletteIndices(ITexture texture)
    {
        if (texture is PaletteShadedTexture shaded)
            return shaded.UsedIndices;

        return texture is IReadOnlyTexture<byte> eightBit ? BlitUtil.DistinctColors(eightBit.PixelData) : null;
    }

    void RebuildLayer(LogicalSubImage lsi, int frameNumber, Span<uint> toBuffer, IReadOnlyTexture<uint> palette, uint empty)
    {
        ArgumentNullException.ThrowIfNull(lsi);
        ArgumentNullException.ThrowIfNull(palette);

        foreach (var component in lsi.Components)
        {
            if (component.Texture == null)
                continue;

            int frame = component.Regions == null
                ? frameNumber % component.Texture.Regions.Count
                : component.Regions[frameNumber % component.Regions.Length];

            int factor = lsi.Scale / ScaleOf(component.Texture);
            int palFrame = frameNumber % palette.Height;
            var paletteRow = palette.GetRegionBuffer(palFrame).Buffer;
            var marked = paletteRow.ToArray(); // For the shader (ExtrudedTileMapSF): these don't get darker with the distance, or not at night
            for (int i = Math.Min(FirstLuminousIndex, FirstSteadyIndex); i < marked.Length; i++)
                if (marked[i] >> 24 == 0xff)
                    marked[i] = marked[i] & 0xffffff | (i >= FirstLuminousIndex ? Luminous : Steady);
            paletteRow = marked;

            if (component.IsMarked)
                paletteRow = Mark(paletteRow);

            // In a wall with holes entry 0 is a hole, whichever picture it comes from. A picture without transparent parts replaces
            // everything below it, so it makes holes where the wall had none.
            byte? transparentColor = component.TransparentColor;
            bool isReplacing = transparentColor == null && (lsi.IsAlphaTested || lsi.Tint != null);
            if (isReplacing)
                transparentColor = 0;

            switch (component.Texture)
            {
                case IReadOnlyTexture<byte> eightBitTexture:
                {
                    var from = BlitUtil.Enlarge(eightBitTexture.GetRegionBuffer(frame), factor);
                    if (TryGetDestination(lsi, component, frame, from.Width, from.Height, toBuffer, out var to))
                    {
                        if (isReplacing) Clear(to, empty);
                        BlitUtil.BlitTiled8To32(from, to, paletteRow, component.Alpha, transparentColor);
                    }

                    break;
                }

                case PaletteShadedTexture shadedTexture:
                {
                    var from = BlitUtil.Enlarge(shadedTexture.GetRegionBuffer(frame), factor);
                    if (TryGetDestination(lsi, component, frame, from.Width, from.Height, toBuffer, out var to))
                    {
                        if (isReplacing) Clear(to, empty);
                        BlitUtil.BlitTiled32(ApplyPalette(from, paletteRow, transparentColor), to);
                    }

                    break;
                }

                case IReadOnlyTexture<uint> trueColorTexture:
                {
                    var from = BlitUtil.Enlarge(trueColorTexture.GetRegionBuffer(frame), factor);
                    if (component.IsMarked)
                        from = new ReadOnlyImageBuffer<uint>(from.Width, from.Height, from.Stride, Mark(from.Buffer));

                    if (TryGetDestination(lsi, component, frame, from.Width, from.Height, toBuffer, out var to))
                    {
                        if (isReplacing) Clear(to, empty);
                        BlitUtil.BlitTiled32(from, to);
                    }

                    break;
                }
            }
        }
    }

    static uint[] Mark(ReadOnlySpan<uint> pixels)
    {
        var result = pixels.ToArray();
        for (int i = 0; i < result.Length; i++)
            if ((result[i] & Solid) is Solid or Steady or Luminous)
                result[i] -= MarkOffset;
        return result;
    }

    static void Clear(ImageBuffer<uint> area, uint colour)
    {
        for (int y = 0; y < area.Height; y++)
            area.Buffer.Slice(y * area.Stride, area.Width).Fill(colour);
    }

    static ReadOnlyImageBuffer<uint> ApplyPalette(ReadOnlyImageBuffer<uint> from, ReadOnlySpan<uint> palette, byte? transparentColor)
    {
        var pixels = new uint[from.Width * from.Height];
        for (int y = 0; y < from.Height; y++)
        {
            var row = from.Buffer.Slice(y * from.Stride, from.Width);
            for (int x = 0; x < row.Length; x++)
                if (PaletteShadedTexture.PaletteIndex(row[x]) != transparentColor)
                    pixels[y * from.Width + x] = PaletteShadedTexture.Shade(row[x], palette) & 0xffffff | palette[PaletteShadedTexture.PaletteIndex(row[x])] & 0xff000000;
        }

        return new ReadOnlyImageBuffer<uint>(from.Width, from.Height, from.Width, pixels);
    }

    bool TryGetDestination(LogicalSubImage lsi, SubImageComponent component, int frame, int sourceWidth, int sourceHeight, Span<uint> toBuffer, out ImageBuffer<uint> to)
    {
        int x = component.X * lsi.Scale;
        int y = component.Y * lsi.Scale;
        int width = component.W * lsi.Scale ?? sourceWidth;
        int height = component.H * lsi.Scale ?? sourceHeight;

        if (x + width > Width || y + height > Height)
        {
            CoreTrace.Log.Warning(
                "MultiTexture",
                $"Tried to write an oversize component to {Name}: {component.Texture.Name}:{frame} is ({width}x{height}) @ ({x}, {y}) but multitexture is only ({Width}x{Height})");
            to = default;
            return false;
        }

        to = new ImageBuffer<uint>(width, height, Width, toBuffer.Slice(y * Width + x, width + (height - 1) * Width));
        return true;
    }
}
