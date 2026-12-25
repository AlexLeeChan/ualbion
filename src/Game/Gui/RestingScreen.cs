using UAlbion.Core;
using UAlbion.Api.Visual;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;

namespace UAlbion.Game.Gui;

/// <summary>The picture of the camp fire, in front of the map and behind all windows</summary>
public class RestingScreen : GameComponent
{
    const int Width = 360, Height = 192; // Everything above the status bar

    public RestingScreen()
    {
        // Whoever has put up the picture may never come back to take it away: the end of a game breaks off everything that is still waiting.
        // Loading comes with another map
        On<GameOverEvent>(_ => Remove());

        // If an hour of the night brings a scene or leads away, then that is seen on the map (Do_script, Do_map_exit). Only texts stand in
        // front of the camp fire. The chains of the original don't do it, as they ask whether the party is waiting
        On<DoScriptEvent>(_ => Remove());
        On<UnloadMapEvent>(_ => Remove());
    }

    protected override void Subscribed()
    {
        if (Children.Count > 0)
            return;

        AttachChild(new UiFixedPositionElement(Base.UiBackground.Slab, UiConstants.UiExtents, Game.Combat.BattleView.BackdropLayer, goesOn: true));
        var picture = (SpriteId)(Config.AssetId)(PictureId)Base.Picture.PartyResting;
        if (Assets.LoadTexture(picture) is not { Regions.Count: > 0 } texture)
            return;

        var size = texture.LogicalSize(0);
        var place = new Rectangle((Width - (int)size.X) / 2, (Height - (int)size.Y) / 2, (int)size.X, (int)size.Y);
        AttachChild(new UiFixedPositionElement(picture, place, Game.Combat.BattleView.BackdropLayer + 1));
    }
}
