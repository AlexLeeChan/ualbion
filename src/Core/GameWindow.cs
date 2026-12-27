using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;

namespace UAlbion.Core;

public class GameWindow : ServiceComponent<IGameWindow>, IGameWindow
{
    readonly GameWindowResizedEvent _resizedEvent = new();
    int _width;
    int _height;

    Vector2 _uiOffset;
    Vector2 _uiToNorm;
    Vector2 _normToUi;
    Vector2 _normToPixel;
    Vector2 _pixelToNorm;

    public GameWindow(int width, int height, int uiWidth, int uiHeight)
    {
        _width = width;
        _height = height;
        UiWidth = uiWidth;
        UiHeight = uiHeight;
    }

    /// <summary>
    /// How large the picture is drawn for a window of this size. The interface has to fill the window up to its height (or its width, if the window is narrower
    /// than 3:2), whatever that is as a multiple of the original, e.g. 4.5. But letters and small pictures are only even in a whole multiple. So the
    /// picture is drawn at least twice as large as the window, in a whole multiple (9), and only as a whole it is brought to the size of the window. Twice, as
    /// then the map also has whole multiples to choose from (see <see cref="Oversampling"/>) and HD pictures lose nothing. On large screens the next whole
    /// multiple is enough: a maximised window with 4K would be drawn with 8K. Everything in the game counts in
    /// pixels of this picture; only what comes from the real window has to be converted, see <see cref="PictureScale"/>
    /// </summary>
    public static (int Width, int Height) GetPictureSize(int width, int height, int uiWidth, int uiHeight)
    {
        if (width <= 0 || height <= 0)
            return (width, height);

        double scale = Math.Min((double)width / uiWidth, (double)height / uiHeight);
        double whole = Math.Floor(scale + 0.001);
        if (whole >= 1 && Math.Min(width - whole * uiWidth, height - whole * uiHeight) < 2) // Nothing to gain, and nothing is resampled
            return (width, height);

        double factor = Math.Ceiling((scale < LargeScale ? 2 : 1) * scale - 0.001) / scale;
        return ((int)Math.Round(width * factor), (int)Math.Round(height * factor));
    }

    const double LargeScale = 5; // From here on once as large. 4.5 is 1920 x 1080

    /// <summary>The real window has another size</summary>
    public void ResizeWindow(int width, int height)
    {
        var (pictureWidth, pictureHeight) = GetPictureSize(width, height, UiWidth, UiHeight);
        PictureScale = width > 0 && height > 0 ? new Vector2((float)pictureWidth / width, (float)pictureHeight / height) : Vector2.One;
        Resize(pictureWidth, pictureHeight);
    }

    /// <summary>The size of the picture</summary>
    public void Resize(int width, int height)
    {
        _width = width;
        _height = height;
        Recalculate();
        Raise(_resizedEvent);
    }

    public int GuiScale { get; private set; }
    public int UiWidth { get; }
    public int UiHeight { get; }
    public int PixelWidth => _width;
    public int PixelHeight => _height;
    public Vector2 Size => new(_width, _height);
    public Vector2 PictureScale { get; private set; } = Vector2.One;
    public int Oversampling => Math.Max(1, (int)MathF.Round(PictureScale.X));

    // UI Coordinates:
    // Top left corner in original game = (0,0)
    // Bottom right corner in original game = (360, 240)
    // + bottom 48 pixels reserved for status bar, so viewport is 192 high.
    // Scaled up to nearest whole multiple that will fit, in the picture of the game that is all of the height or the width
    // w/ letterboxing to compensate for aspect ratio differences.
    public Vector2 UiToNorm(Vector2 pos) => UiToNormRelative(pos) - _uiOffset;
    public Vector2 NormToUi(Vector2 pos) => NormToUiRelative(pos + _uiOffset);
    public Vector2 NormToPixel(Vector2 pos) => NormToPixelRelative(new Vector2(pos.X + 1.0f, pos.Y - 1.0f));
    public Vector2 PixelToNorm(Vector2 pos) => PixelToNormRelative(pos - Size / 2.0f);
    public Vector2 UiToNormRelative(Vector2 pos) => pos * _uiToNorm;
    public Vector2 NormToUiRelative(Vector2 pos) => pos * _normToUi;
    public Vector2 NormToPixelRelative(Vector2 pos) => pos * _normToPixel;
    public Vector2 PixelToNormRelative(Vector2 pos) => pos * _pixelToNorm;
    public Vector2 PixelToUi(Vector2 pos) => NormToUi(PixelToNorm(pos));

    public Rectangle UiToPixel(Rectangle rect)
    {
        var pos = NormToPixel(UiToNorm(rect.Position));
        var size = NormToPixelRelative(UiToNormRelative(rect.Size));
        return new Rectangle(
            (int)MathF.Round(pos.X), // 3.9999 is 4
            (int)MathF.Round(pos.Y),
            (int)MathF.Round(size.X),
            (int)MathF.Round(size.Y));
    }

    void Recalculate()
    {
        float widthRatio = (float)_width / UiWidth;
        float heightRatio = (float)_height / UiHeight;
        int scale = (int)Math.Min(widthRatio, heightRatio);
        GuiScale = scale == 0 ? 1 : scale;

        _uiToNorm = new Vector2(
            2.0f * GuiScale / _width,
            -2.0f * GuiScale / _height);

        _normToUi = new Vector2(
            _width / (2.0f * GuiScale),
            -_height / (2.0f * GuiScale));

        _normToPixel = new Vector2(
            _width / 2.0f,
            -_height / 2.0f);

        _pixelToNorm = new Vector2(
            2.0f / _width,
            -2.0f / _height);

        // In the middle, and at the lower edge. On whole pixels, or the letters would not be even
        int left = (_width - UiWidth * GuiScale) / 2;
        _uiOffset = new Vector2(
            1.0f - 2.0f * left / _width,
            1.0f - 2 * GuiScale * (float)UiHeight / _height);
    }
}
