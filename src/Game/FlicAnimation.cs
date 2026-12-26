using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Flic;
using UAlbion.Formats.Ids;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;

namespace UAlbion.Game;

/// <summary>
/// One of the animations in the files of the game. It only moves when it is told to, see <see cref="Play"/>, and shows nothing before.
/// </summary>
public class FlicAnimation : GameComponent
{
    const float LongestPause = 0.5f; // It doesn't try to make up for more

    readonly VideoId _id;
    readonly DrawLayer _layer;
    readonly int _x;
    readonly int _y;
    readonly bool _changesColours;
    readonly bool _isInFrontOfBlack;
    readonly Rectangle _area;
    FlicPlayer _player;
    Rectangle _visible; // Within the animation
    SimpleTexture<byte> _texture;
    PaletteId _previousPalette;
    bool _isPaletteChanged;
    int _left;
    float _elapsed;
    Action _continuation;

    /// <param name="area">Whatever is outside of it can't be seen</param>
    /// <param name="isInFrontOfBlack">Then it ends softly in a wide window</param>
    public FlicAnimation(VideoId id, DrawLayer layer, int x, int y, Rectangle area, bool changesColours, bool isInFrontOfBlack = false)
    {
        _id = id;
        _layer = layer;
        (_x, _y) = (x, y);
        _area = area;
        _changesColours = changesColours;
        _isInFrontOfBlack = isInFrontOfBlack;
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
        On<SkipFilmEvent>(_ => SkipToEnd()); // In the original only that of the defeat can be ended
    }

    public int FrameCount => _player?.FrameCount ?? 0;
    public int Height => _player?.Height ?? 0;
    public int FramesShown => _player?.Count ?? 0;

    protected override void Subscribed()
    {
        if (_player != null || Assets.LoadVideo(_id) is not { } flic)
            return;

        _player = flic.Play();
        int left = Math.Max(_area.X - _x, 0);
        int top = Math.Max(_area.Y - _y, 0);
        int width = Math.Min(_player.Width, _area.X + _area.Width - _x) - left;
        int height = Math.Min(_player.Height, _area.Y + _area.Height - _y) - top;
        if (width <= 0 || height <= 0)
            return;

        _visible = new Rectangle(left, top, width, height);
        var size = new Vector2(width, height);
        _texture = new SimpleTexture<byte>(_id, $"V:{_id}", width, height, [new Region(Vector2.Zero, size, size, 0)]);
        AttachChild(new ScreenPicture(
            new Sprite(SpriteId.None, _layer, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.TopLeft, _ => _texture),
            new Rectangle(_x + left, _y + top, width, height),
            _isInFrontOfBlack && width >= _area.Width));
    }

    /// <summary>Shows the next pictures, each for its time. The continuation is always called, also when the animation disappears before</summary>
    public void Play(int frames, Action continuation)
    {
        Finish();
        (_left, _continuation, _elapsed) = (frames, continuation, 0);
        Raise(new PushInputModeEvent(Formats.Config.InputMode.Film));
        Raise(new PushMouseModeEvent(Formats.Config.MouseMode.Film));
        NextFrame();
    }

    /// <summary>Whoever is waiting belongs to a game that doesn't exist any more</summary>
    public void Forget()
    {
        if (_continuation != null)
            _continuation = static () => { };
    }

    void Update(float seconds)
    {
        if (_left == 0)
            return;

        _elapsed = Math.Min(_elapsed + seconds, LongestPause);
        while (_left > 0 && _elapsed >= _player.FrameSeconds)
        {
            _elapsed -= _player.FrameSeconds;
            if (--_left > 0) NextFrame();
            else Finish();
        }
    }

    /// <summary>The last picture stays, and the map keeps its colours: the script goes on with both. Whoever waits is told as always</summary>
    void SkipToEnd()
    {
        if (_continuation == null)
            return;

        bool hasColours = false;
        for (; _left > 1; _left--)
        {
            _player.NextFrame();
            hasColours |= _player.PaletteChanged;
        }

        if (hasColours && _changesColours)
            UpdatePalette();
        Draw();
        Finish();
    }

    void Finish()
    {
        if (_continuation == null)
            return;

        var continuation = _continuation;
        (_left, _continuation) = (0, null);
        Raise(new PopInputModeEvent());
        Raise(new PopMouseModeEvent());
        continuation();
    }

    void NextFrame()
    {
        _player.NextFrame();
        if (_player.PaletteChanged && _changesColours)
            UpdatePalette();
        Draw();
    }

    void Draw()
    {
        if (_texture == null)
            return;

        var target = _texture.GetMutableLayerBuffer(0).Buffer;
        for (int y = 0; y < _visible.Height; y++)
            _player.Pixels.AsSpan((_visible.Y + y) * _player.Width + _visible.X, _visible.Width).CopyTo(target[(y * _visible.Width)..]);
    }

    void UpdatePalette()
    {
        var current = TryResolve<IPaletteManager>()?.Day;
        if (current == null)
            return;

        if (!_isPaletteChanged && current.Id != 0)
            _previousPalette = PaletteId.FromUInt32(current.Id);

        // The interface keeps its colours
        var colours = current.Texture.GetLayerBuffer(0).GetRow(0).ToArray();
        _player.Palette.AsSpan(1, FlicPlayer.ChangeableColours - 1).CopyTo(colours.AsSpan(1));
        _isPaletteChanged = true;
        Raise(new LoadRawPaletteEvent($"P:V:{_id}", colours));
    }

    protected override void Unsubscribed()
    {
        // Unless the script has already chosen other colours
        if (_isPaletteChanged && !_previousPalette.IsNone && TryResolve<IPaletteManager>()?.Day?.Id == 0)
            Raise(new LoadPaletteEvent(_previousPalette));

        _isPaletteChanged = false;
        Finish();
    }
}
