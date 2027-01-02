using System;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Smacker;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Game.Audio;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;

namespace UAlbion.Game;

/// <summary>
/// One of the films on the CD, the intro or the credits. It takes the whole window and has its own sound, everything else is silent
/// meanwhile. Any key and any click ends it, in the original only Escape does. A damaged film ends in the same way: the intro runs at every start of the program, which must
/// never fail because of it.
/// </summary>
public class Film : GameComponent
{
    // The original shows films in a mode with 320 x 200 points that fills the same screen as the 360 x 240 of the game
    const float ScreenWidth = 320;
    const float ScreenHeight = 200;
    static readonly Vector2 UiSize = new(UiConstants.UiExtents.Width, UiConstants.UiExtents.Height);

    readonly VideoId _id;
    readonly Action _continuation;
    SmackerFile _film;
    SmackerPlayer _player;
    SimpleTexture<uint> _texture;
    Sprite _picture;
    PictureSides _sides;
    HdVideo _hd;
    Sprite _hdPicture;
    bool _isHdOpened;
    ISoundOutput _output;
    ISoundChannel _sound;
    bool _wasPaused;
    bool _isStarted;
    double _elapsed;

    /// <param name="film">Only for tests, otherwise the one with the id</param>
    public Film(VideoId id, Action continuation, SmackerFile film = null)
    {
        _id = id;
        _continuation = continuation;
        _film = film;
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
        On<SkipFilmEvent>(_ => Finish());
        On<GameWindowResizedEvent>(_ => Place());
    }

    /// <summary>The number of the picture that can be seen</summary>
    public int Frame => _player?.Frame ?? -1;

    /// <summary>The HD pictures are seen now</summary>
    public bool IsHd => _hdPicture?.IsActive == true;

    protected override void Subscribed()
    {
        _film ??= Assets.LoadFilm(_id);
        if (_film == null)
        {
            Warn($"The film {_id} is missing, it should be in the folder CD/VIDEO");
            return;
        }

        if (!Try(() => _player = _film.Play()))
        {
            _film = null; // Ends with the next picture
            return;
        }

        _texture = Build(_film.Width, _film.Height);
        var background = Build(1, 1);
        background.MutablePixelData[0] = 0xff000000;
        AttachChild(new ScreenPicture(BuildSprite(background, DrawLayer.InterfaceOverlay + 0x10), null));
        _picture = AttachChild(BuildSprite(_texture, DrawLayer.InterfaceOverlay + 0x11));
        _sides = AttachChild(new PictureSides(DrawLayer.InterfaceOverlay + 0x12));
        Place();

        Raise(new PushInputModeEvent(InputMode.Film));
        Raise(new PushMouseModeEvent(MouseMode.Film));
        Raise(new ShowCursorEvent(false));
        _output = TryResolve<ISoundOutput>();
        _wasPaused = _output?.IsPaused ?? false;
        if (_film.SampleRate > 0) // The credits have no sound. The music at the end of the story goes on
            Raise(new PauseSoundEvent(true));
    }

    SimpleTexture<uint> Build(int width, int height)
    {
        var size = new Vector2(width, height);
        return new SimpleTexture<uint>(_id, $"V:{_id}:{width}", width, height, [new Region(Vector2.Zero, size, size, 0)]);
    }

    static Sprite BuildSprite(ITexture texture, DrawLayer layer, SpriteSampler sampler = SpriteSampler.Point) =>
        new(SpriteId.None, layer, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.TopLeft, _ => texture) { Sampler = sampler };

    /// <summary>As large as the window allows, with the proportions of the screen of the game</summary>
    void Place()
    {
        if (_picture == null || TryResolve<IGameWindow>() is not { } window)
            return;

        var (position, size) = GetPlace(window.Size, new Vector2(_film.Width, _film.Height));
        foreach (var picture in new[] { _picture, _hdPicture })
        {
            if (picture == null) continue;
            picture.Position = new Vector3(2 * position.X / window.Size.X - 1, 1 - 2 * position.Y / window.Size.Y, 0);
            picture.Size = new Vector2(2 * size.X / window.Size.X, -2 * size.Y / window.Size.Y);
        }

        _sides.Place(new Vector2(_picture.Position.X, _picture.Position.Y), _picture.Size);
    }

    /// <summary>In pixels of the window, from its top left corner</summary>
    public static (Vector2 Position, Vector2 Size) GetPlace(Vector2 window, Vector2 film)
    {
        var screen = UiSize * MathF.Min(window.X / UiSize.X, window.Y / UiSize.Y);
        var size = screen * film / new Vector2(ScreenWidth, ScreenHeight);
        return ((window - size) / 2, size);
    }

    /// <summary>False if there is something in the film that can't be shown</summary>
    bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
#pragma warning disable CA1031 // Whatever is wrong with the file, the game goes on without the film
        catch (Exception e)
#pragma warning restore CA1031
        {
            Error($"The film {_id} is damaged and ends here (picture {Frame}): {e.Message}");
            return false;
        }
    }

    void Update(float seconds)
    {
        if (_film == null || !Try(() => ShowNext(seconds)) || _elapsed >= _film.DurationSeconds)
            Finish();
    }

    void ShowNext(float seconds)
    {
        if (_isStarted) _elapsed += seconds;
        else // The time before belongs to the loading
        {
            _isStarted = true;
            if (_film.SampleRate > 0)
                _sound = _output?.PlayFilm(BuildSound(_film));
        }

        if (_elapsed >= _film.DurationSeconds)
            return;

        bool isNew = false;
        while (_player.Frame < _elapsed / _film.FrameSeconds - 1 && _player.NextFrame())
            isNew = true;

        if (isNew)
        {
            var target = _texture.GetMutableLayerBuffer(0).Buffer;
            for (int i = 0; i < target.Length; i++)
                target[i] = _player.Palette[_player.Pixels[i]];
        }

        if (_player.Frame >= 0)
            ShowHd();
    }

    /// <summary>As the player wishes it now. The switch itself waits for the end of the film, the other pictures of the game have time until then</summary>
    void ShowHd()
    {
        var mods = TryResolve<IModApplier>();
        bool isWanted = mods?.HasHd == true && ReadVar(V.User.Gameplay.HdGraphics);
        bool isFirst = isWanted && !_isHdOpened;
        if (isFirst)
        {
            _isHdOpened = true;
            _hd = HdVideo.Open(mods, TryResolve<IPictureDecoder>(), _id, _film.Digest, _film.Width, _film.Height, _film.FrameCount, false);
            if (_hd != null)
            {
                _hd.Crop(new Rectangle(0, 0, _film.Width, _film.Height));
                _hdPicture = AttachChild(BuildSprite(_hd.Texture, DrawLayer.InterfaceOverlay + 0x11, SpriteSampler.TriLinear));
                Place();
            }
        }

        if (_hd == null)
            return;

        // Only at the beginning, later the original is there to be seen
        bool isShown = isWanted && _hd.Show(_player.Frame, default, isFirst && _player.Frame == 0 ? TimeSpan.FromSeconds(_film.FrameSeconds) : default);
        (_hdPicture.IsActive, _picture.IsActive) = (isShown, !isShown);
    }

    public static ISample BuildSound(SmackerFile film)
    {
        ArgumentNullException.ThrowIfNull(film);
        var samples = film.DecodeAudio();
        if (film.AudioIs16Bit || film.AudioIsStereo)
            throw new NotSupportedException("Only the sound of the two films on the CD is supported: 8 bits, one channel");

        return new AlbionSample { SampleRate = film.SampleRate, Channels = 1, BytesPerSample = 1, Samples = samples };
    }

    void Finish()
    {
        Remove();
        _continuation?.Invoke();
    }

    protected override void Unsubscribed()
    {
        _hd?.Dispose();
        _hd = null;
        _isHdOpened = false;
        if (_hdPicture != null)
        {
            RemoveChild(_hdPicture);
            _hdPicture = null;
        }

        if (_film == null)
            return;

        _sound?.Stop();
        Raise(new ShowCursorEvent(true));
        Raise(new PopMouseModeEvent());
        Raise(new PopInputModeEvent());
        if (_film.SampleRate > 0)
            Raise(new PauseSoundEvent(_wasPaused));
        _film = null;
    }
}
