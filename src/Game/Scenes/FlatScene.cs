using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Visual;
using UAlbion.Formats.Config;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;

namespace UAlbion.Game.Scenes;

public interface IFlatScene : IScene { }
[Scene(SceneId.World2D)]
public class FlatScene : Container, IFlatScene
{
    public ICamera Camera { get; }
    public FlatScene() : base(nameof(SceneId.World2D))
    {
        Camera = AttachChild(new OrthographicCamera());
        AttachChild(new CameraMotion2D(Camera));
    }

    // Before the children: when a conversation goes on after a visit to a shop, its keys have to be on top
    protected override void Subscribing() => Raise(new PushInputModeEvent(InputMode.World2D));
    protected override void Unsubscribed() => Raise(new PopInputModeEvent());
}