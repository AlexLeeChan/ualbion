using System;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;

namespace UAlbion.Game.Veldrid;

/// <summary>
/// Captures a small thumbnail of the live game view and writes it next to the save file when the
/// game is saved (SAVE.NNN.png), so the load/save menu can show a screenshot per slot (#74).
/// Saving is mostly done from the menu, which hides the game. So the last picture of the world is read when it goes
/// away, before anything else is drawn, and never while somebody walks through it: that takes as long as several frames.
/// </summary>
public class SaveThumbnailManager : Component
{
    public const int ThumbWidth = 192;
    public const int ThumbHeight = 120;

    readonly object _lock = new();
    Image<Bgra32> _latest; // cached, already downscaled to thumbnail size
    bool _isWorldSeen; // In the last picture

    public SaveThumbnailManager()
    {
        On<PreSwapBuffersEvent>(_ => _isWorldSeen = IsWorld(TryResolve<ISceneManager>()?.ActiveSceneId));
        On<SetSceneEvent>(e =>
        {
            if (!IsWorld(e.SceneId))
                Capture();
        });
        On<SaveGameEvent>(OnSave);
    }

    static bool IsWorld(SceneId? scene) => scene is SceneId.World2D or SceneId.World3D;

    void Capture()
    {
        if (!_isWorldSeen)
            return;

        _isWorldSeen = false;
        var engine = TryResolve<IVeldridEngine>();
        if (engine == null)
            return;

        Image<Bgra32> full = null;
        try
        {
            full = engine.CaptureSwapchain();
            if (full == null)
                return;

            var thumb = full.Clone(c => c.Resize(ThumbWidth, ThumbHeight));
            lock (_lock)
            {
                _latest?.Dispose();
                _latest = thumb;
            }
        }
        catch (Exception ex) { Warn($"[SaveThumbnail] capture failed: {ex.Message}"); }
        finally { full?.Dispose(); }
    }

    void OnSave(SaveGameEvent e)
    {
        if (TryResolve<IGameState>()?.CanSave == false)
            return;

        using var _ = LoadTimes.Of("picture of the saved game");
        Capture(); // Saved while one walks: it is still there
        Image<Bgra32> snapshot;
        lock (_lock)
            snapshot = _latest?.Clone();

        if (snapshot == null)
            return;

        try
        {
            var path = Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{e.Id:D3}.png");
            using var stream = Resolve<UAlbion.Api.IFileSystem>().OpenWriteTruncate(path);
            snapshot.SaveAsPng(stream);
        }
        catch (Exception ex) { Warn($"[SaveThumbnail] write failed: {ex.Message}"); }
        finally { snapshot.Dispose(); }
    }

    protected override void Unsubscribed()
    {
        lock (_lock)
        {
            _latest?.Dispose();
            _latest = null;
        }
    }
}
