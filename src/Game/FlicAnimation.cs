using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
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
    ScreenPicture _picture;
    ScreenPicture _hdPicture;
    HdVideo _hd;
    bool _isHdOpened;
    byte[] _digest; // Of the original
    int _countOfAnswer;
    bool _isAsInFirstRound;
    readonly List<int> _firstRound = []; // A number for the points of each picture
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
        On<PicturesChangedEvent>(_ => ShowHd());
        On<SkipFilmEvent>(_ => SkipToEnd()); // In the original only that of the defeat can be ended
    }

    public int FrameCount => _player?.FrameCount ?? 0;
    public int Height => _player?.Height ?? 0;
    public int FramesShown => _player?.Count ?? 0;

    /// <summary>The HD pictures are seen now</summary>
    public bool IsHd => _hdPicture?.IsActive == true;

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
        _picture = AttachChild(BuildPicture(_texture, SpriteSampler.Point));
        _digest = flic.Digest;
        OpenHd(_digest); // Now, so the first one may be ready when it is told to play
    }

    ScreenPicture BuildPicture(ITexture texture, SpriteSampler sampler) => new(
        new Sprite(SpriteId.None, _layer, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.TopLeft, _ => texture) { Sampler = sampler },
        new Rectangle(_x + _visible.X, _y + _visible.Y, _visible.Width, _visible.Height),
        _isInFrontOfBlack && _visible.Width >= _area.Width);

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
        {
            ShowHd(); // It may have been too late for the last one
            return;
        }

        _elapsed = Math.Min(_elapsed + seconds, LongestPause);
        while (_left > 0 && _elapsed >= _player.FrameSeconds)
        {
            _elapsed -= _player.FrameSeconds;
            if (--_left > 0) NextFrame();
            else Finish();
        }

        ShowHd();
    }

    /// <summary>The script goes on with the last picture. The colours come with the first one, in all of them. Whoever waits is told as always</summary>
    void SkipToEnd()
    {
        if (_continuation == null)
            return;

        for (; _left > 1; _left--)
            Advance();
        Draw(true);
        Finish();
    }

    void Finish()
    {
        if (_continuation == null)
            return;

        var continuation = _continuation;
        (_left, _continuation) = (0, null);
        Raise(new PopMouseModeEvent()); // First, see InputManager
        Raise(new PopInputModeEvent());
        continuation();
    }

    void NextFrame()
    {
        Advance();
        if (_player.PaletteChanged && _changesColours)
            UpdatePalette();
        Draw();
    }

    void Advance()
    {
        _player.NextFrame();
        if (_player.Count > _player.FrameCount)
            return;

        var hash = new HashCode();
        hash.AddBytes(_player.Pixels);
        _firstRound.Add(hash.ToHashCode());
    }

    /// <summary>Where the last picture leads back to the first one some points stay different. There are no HD pictures of those, only of the first round</summary>
    bool IsAsInFirstRound(int picture)
    {
        if (_player.Count <= _player.FrameCount)
            return true;

        if (_countOfAnswer == _player.Count)
            return _isAsInFirstRound;

        var hash = new HashCode();
        hash.AddBytes(_player.Pixels);
        (_countOfAnswer, _isAsInFirstRound) = (_player.Count, hash.ToHashCode() == _firstRound[picture]);
        return _isAsInFirstRound;
    }

    void OpenHd(byte[] digest)
    {
        if (_isHdOpened || _texture == null || TryResolve<IModApplier>() is not { IsHd: true } mods)
            return;

        _isHdOpened = true;
        _hd = HdVideo.Open(mods, TryResolve<IPictureDecoder>(), _id, digest, _player.Width, _player.Height, _player.FrameCount, true);
        if (_hd == null)
            return;

        _hd.Crop(_visible);
        _hdPicture = BuildPicture(_hd.Texture, SpriteSampler.TriLinear);
        _hdPicture.IsActive = false;
        AttachChild(_hdPicture);
    }

    /// <summary>The original goes on below, for the time, the colours of the map and the points where there is nothing</summary>
    void ShowHd(bool mayWait = false)
    {
        if (_player == null || _player.Count == 0 || _texture == null)
            return;

        OpenHd(_digest);
        if (_hd == null)
            return;

        bool isShown = false;
        int picture = (_player.Count - 1) % _player.FrameCount;
        if (TryResolve<IModApplier>()?.IsHd == true)
        {
            if (IsAsInFirstRound(picture)) isShown = _hd.Show(picture, _player.Pixels, mayWait ? TimeSpan.FromSeconds(_player.FrameSeconds) : default);
            else _hd.Skip(picture);
        }

        (_hdPicture.IsActive, _picture.IsActive) = (isShown, !isShown);
    }

    void Draw(bool isJump = false)
    {
        if (_texture == null)
            return;

        var target = _texture.GetMutableLayerBuffer(0).Buffer;
        for (int y = 0; y < _visible.Height; y++)
            _player.Pixels.AsSpan((_visible.Y + y) * _player.Width + _visible.X, _visible.Width).CopyTo(target[(y * _visible.Width)..]);

        ShowHd(_player.Count == 1 || isJump); // Otherwise the ones ahead are there, or the last one is good enough for a moment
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
        _hd?.Dispose();
        _hd = null;
        _isHdOpened = false;
        if (_hdPicture != null)
        {
            RemoveChild(_hdPicture);
            _hdPicture = null;
            _picture.IsActive = true;
        }

        Finish();
    }
}
