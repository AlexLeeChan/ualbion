using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Config;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;

namespace UAlbion.Game.Combat;

[Scene(SceneId.Combat)]
public class CombatScene : Container, IScene
{
    bool _clockWasRunning;
    public ICamera Camera { get; }
    public CombatScene() : base(nameof(SceneId.Combat))
    {
        Camera = AttachChild(new PerspectiveCamera());
    }

    // Before the children: a window that comes back with this screen has its keys on top, see FlatScene
    protected override void Subscribing()
    {
        Raise(new PushMouseModeEvent(MouseMode.Normal2D));
        Raise(new PushInputModeEvent(InputMode.Combat));
    }

    protected override void Subscribed()
    {
        _clockWasRunning = Resolve<IClock>().IsRunning;
        if (_clockWasRunning)
            Raise(new StopClockEvent());

        Raise(new SetClearColourEvent(0, 0, 0, 1)); // Beside the picture. The map in 3D brings its own again

        // Note: the world keeps rendering during combat; the painted backdrop covers it
        // (a NoDepthTest sprite in Battle, like the combat UI). ShowMapEvent(false/true)
        // hides the map but does NOT restore it cleanly on re-show, so it stays unused.
    }

    protected override void Unsubscribed()
    {
        Raise(new PopMouseModeEvent());
        Raise(new PopInputModeEvent());

        if (_clockWasRunning)
            Raise(new StartClockEvent());
    }
}