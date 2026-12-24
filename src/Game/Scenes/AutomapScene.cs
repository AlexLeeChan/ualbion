using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Config;
using UAlbion.Game.Events;

namespace UAlbion.Game.Scenes;

public interface IAutoMapScene : IScene { }
[Scene(SceneId.Automap)]
public class AutomapScene : Container, IAutoMapScene
{
    bool _clockWasRunning;
    public ICamera Camera { get; }
    public AutomapScene() : base(nameof(SceneId.Automap))
    {
        Camera = AttachChild(new OrthographicCamera());
    }

    protected override void Subscribed()
    {
        // Time stands still while the party looks at the map
        _clockWasRunning = Resolve<IClock>().IsRunning;
        if (_clockWasRunning)
            Raise(new StopClockEvent());

        Raise(new SetClearColourEvent(0, 0, 0, 1)); // Beside the parchment. The map in 3D brings its own again
        Raise(new PushMouseModeEvent(MouseMode.Normal2D));
        Raise(new PushInputModeEvent(InputMode.Automap));
    }

    protected override void Unsubscribed()
    {
        Raise(new PopMouseModeEvent());
        Raise(new PopInputModeEvent());

        if (_clockWasRunning)
            Raise(new StartClockEvent());
    }
}