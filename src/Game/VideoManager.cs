using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;

namespace UAlbion.Game;

/// <summary>What is shown instead of the map or on top of it</summary>
public interface IVideoManager
{
    /// <summary>Pictures hide the party in the status bar</summary>
    bool HidesPortraits { get; }

    /// <summary>Something large lies over the whole status bar</summary>
    bool HidesStatusBar { get; }

    /// <summary>Nothing can be seen of the map</summary>
    bool HidesMap { get; }

    /// <summary>Something lies over the map, until then nothing moves there</summary>
    bool IsMapFrozen { get; }

    /// <summary>The intro or the credits</summary>
    bool IsFilmRunning { get; }
}

/// <summary>
/// The pictures, animations and coloured areas that scripts put on the screen (SCRIPT.C of the original), and the films of the CD.
/// Everything stays where it was drawn, one thing over the other, until the map is shown again, the screen is filled or the script ends.
/// That an animation is stopped doesn't remove it. Positions and sizes are those of the original's screen, 360 x 240.
///   show_pic, show_picture  a picture. The party disappears from the status bar.
///   play_anim               an animation from its beginning to its end, as often as asked for. The script waits.
///   start_anim              gets one ready without showing anything yet,
///   play                    shows the next pictures of it. Behind the last one comes the first one again.
///   fill_screen             everything above the status bar gets a colour.
/// </summary>
public class VideoManager : ServiceComponent<IVideoManager>, IVideoManager
{
    const int MapHeight = 192; // The status bar is below
    const int MaxLayers = 12;
    const DrawLayer FirstLayer = (DrawLayer)0x2F0; // Above the map, below the interface. See BattleView.BackdropLayer
    const DrawLayer FirstLayerAboveBackpack = DrawLayer.InterfaceOverlay - MaxLayers - 1; // Above all windows
    const DrawLayer BelowPeople = DrawLayer.Overlay;

    static readonly Rectangle Screen = new(0, 0, UiConstants.UiExtents.Width, UiConstants.UiExtents.Height);
    static readonly Rectangle MapArea = new(0, 0, UiConstants.UiExtents.Width, MapHeight);

    readonly List<IComponent> _layers = [];
    FlicAnimation _animation;
    bool _isAnimationStopped = true;
    bool _hasFrame;

    public bool HidesPortraits { get; private set; }
    public bool HidesStatusBar { get; private set; }
    public bool HidesMap { get; private set; }
    public bool IsMapFrozen => _layers.Count > 0;
    public bool IsFilmRunning => Children.Any(x => x is Film);

    public VideoManager()
    {
        OnAsync<PlayAnimationEvent>(Play);
        On<StartAnimEvent>(e => Start(new VideoId(AssetType.Video, e.AnimationId), e.X, e.Y, e.Mode));
        On<StopAnimEvent>(_ => _isAnimationStopped = true);
        OnAsync<PlayEvent>(e => PlayFrames(e.Frames));
        On<ShowPicEvent>(e => ShowPicture(e.PicId, e.X ?? 0, e.Y ?? 0));
        On<ShowPictureEvent>(e => ShowPicture(e.PictureId, e.X, e.Y));
        On<FillScreenEvent>(e => Fill(e.Color));
        On<FillScreen0Event>(_ => Fill(0)); // The original only compares the beginning, so this is fill_screen, without a colour
        On<ShowMapEvent>(_ => Clear());
        On<ScriptEndedEvent>(_ => Clear());
        On<UnloadMapEvent>(_ => Clear());
        On<SessionEndingEvent>(_ =>
        {
            _animation?.Forget();
            Clear();
            RemoveAllChildren(); // A film
        });
        OnAsync<PlayFilmEvent>(PlayFilm);
    }

    AlbionTask PlayFilm(PlayFilmEvent e)
    {
        var source = new AlbionTaskCore("VideoManager.PlayFilm");
        AttachChild(new Film(e.VideoId, source.Complete));
        return source.UntypedTask;
    }

    async AlbionTask Play(PlayAnimationEvent e)
    {
        if (e.Repeats <= 0)
            return;

        int x = e.PositionX;
        int y = e.PositionY;
        if (e.IsRelative && GetTilePosition() is { } tile)
            (x, y) = (x + (int)tile.X, y + (int)tile.Y);

        if (!Start(e.VideoId, x, y, e.Mode))
            return;

        var animation = _animation;
        await PlayFrames(animation.FrameCount * e.Repeats);
        if (_animation != animation) // Something else has begun
            return;

        _isAnimationStopped = true;
        if (!e.IsFromMap) // The map goes on at once, scripts have to say when
            return;

        Clear();
    }

    /// <summary>Where the square of the event is on the screen, or the party if it doesn't belong to one (Play_animation_event)</summary>
    Vector2? GetTilePosition()
    {
        var map = TryResolve<IMapManager>()?.Current;
        if (map == null || map.MapType == MapType.ThreeD)
            return null;

        var (x, y) = Context is EventContext { Source: { AssetId.Type: AssetType.Map } source }
            ? (source.X, source.Y)
            : ((int)map.PartyPosition.X, (int)map.PartyPosition.Y);

        var camera = Resolve<ICameraProvider>().Camera;
        var position = camera.ProjectWorldToNorm(new Vector3(x, y, 0) * map.TileSize);
        return Resolve<IGameWindow>().NormToUi(new Vector2(position.X, position.Y));
    }

    bool Start(VideoId id, int x, int y, int mode)
    {
        const int noPalette = 0x80;
        const int belowPeople = 0;
        const int anywhere = 3;

        // The map gets the colours of the animation. What the original doesn't show of it, beside its screen, would look like a fault then
        if ((mode & noPalette) == 0 && !HidesMap && !_hasFrame)
            AddFrame();

        int placement = mode & ~noPalette;
        var layer = placement == belowPeople && !HidesMap ? BelowPeople : NextLayer();
        var animation = new FlicAnimation(id, layer, x, y, placement == anywhere ? Screen : MapArea, (mode & noPalette) == 0, HidesMap || _hasFrame);
        AttachChild(animation);
        if (animation.FrameCount == 0)
        {
            Warn($"Animation {id} is missing");
            animation.Remove();
            _animation = null;
            return false;
        }

        _animation = animation;
        _isAnimationStopped = false;
        _layers.Add(animation);
        HidesStatusBar |= placement == anywhere && y + animation.Height > MapHeight;
        return true;
    }

    AlbionTask PlayFrames(int count)
    {
        // Without an animation there is nothing to wait for
        if (_animation == null || _isAnimationStopped || count <= 0)
            return AlbionTask.CompletedTask;

        var source = new AlbionTaskCore("VideoManager.PlayFrames");
        _animation.Play(count, source.Complete);
        return source.UntypedTask;
    }

    void ShowPicture(PictureId pictureId, int x, int y)
    {
        var id = (SpriteId)(AssetId)pictureId;
        var texture = Resolve<Formats.IAssetManager>().LoadTexture(id);
        if (texture == null)
            return;

        var size = texture.LogicalSize();
        if (x <= 0 && y <= 0 && x + size.X >= MapArea.Width && y + size.Y >= MapHeight)
        {
            Clear();
            Cover(CommonColor.Black1);
        }

        HidesPortraits = true;
        HidesStatusBar |= y + size.Y > MapHeight;
        Add(new ScreenPicture(new Sprite(id, NextLayer(), SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.TopLeft), new Rectangle(x, y, (int)size.X, (int)size.Y), HidesMap && x <= 0 && x + size.X >= Screen.Width));
    }

    void Fill(int colour)
    {
        Clear();
        Cover(colour is > 0 and <= 255 && Enum.IsDefined((CommonColor)colour) ? (CommonColor)colour : CommonColor.Black1); // 0 is black as well
    }

    /// <summary>The map disappears, also beside the screen of the original</summary>
    void Cover(CommonColor colour)
    {
        HidesMap = true;
        Rectangle? place = IsInBackpack ? new(-Far, -Far, Screen.Width + 2 * Far, MapHeight + Far) : null; // Not the status bar
        Add(new ScreenPicture(ScreenPicture.BuildArea(Resolve<ICommonColors>(), colour, NextLayer()), place));
    }

    const int Far = 5000;
    bool IsInBackpack => TryResolve<ISceneManager>()?.ActiveSceneId == SceneId.Inventory;

    /// <summary>Black around the screen of the original, for windows with another shape</summary>
    void AddFrame()
    {
        _hasFrame = true;
        Rectangle[] places = [new(-Far, -Far, Far, 2 * Far), new(Screen.Width, -Far, Far, 2 * Far), new(0, -Far, Screen.Width, Far)];
        foreach (var place in places)
            Add(new ScreenPicture(ScreenPicture.BuildArea(Resolve<ICommonColors>(), CommonColor.Black1, NextLayer()), place));
    }

    DrawLayer NextLayer()
    {
        if (_layers.Count >= MaxLayers) // Nothing in the game comes near to it
            Clear();

        // Maps are read in the backpack. It fills the screen, so their pictures have to be above it
        return (IsInBackpack ? FirstLayerAboveBackpack : FirstLayer) + (ushort)_layers.Count;
    }

    void Add(IComponent layer)
    {
        AttachChild(layer);
        _layers.Add(layer);
    }

    void Clear()
    {
        _animation = null;
        _isAnimationStopped = true;
        HidesPortraits = HidesStatusBar = HidesMap = _hasFrame = false;
        foreach (var layer in _layers.ToArray())
            layer.Remove();
        _layers.Clear();
    }
}
