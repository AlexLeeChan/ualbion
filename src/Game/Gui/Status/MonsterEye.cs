using UAlbion.Config;
using UAlbion.Formats.Assets.Save;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State;

namespace UAlbion.Game.Gui.Status;

public class MonsterEye : Dialog
{
    static readonly (int, int) Position = (5, 40);
    static readonly (int, int) Size = (32, 27);
    readonly UiSpriteElement _sprite;

    public MonsterEye() : base(DialogPositioning.TopLeft)
    {
        On<FastClockEvent>(_ => Update());
        _sprite = new UiSpriteElement(AssetId.None);
        AttachChild(new FixedPositionStacker().Add(_sprite, Position.Item1, Position.Item2, Size.Item1, Size.Item2));
    }

    void Update()
    {
        bool active = ((Resolve<IGameState>()?.ActiveItems ?? 0) & ActiveItems.MonsterEye) != 0;
        foreach (var child in Children)
            child.IsActive = active;

        if (!active) 
            return;

        // As soon as somebody who hunts the party can see it. Then it can't rest either
        bool detected = TryResolve<IMapManager>()?.Current?.IsPartyWatched == true;
        _sprite.Id = detected ? Base.CoreGfx.MonsterEyeOn : Base.CoreGfx.MonsterEyeOff;
    }
}