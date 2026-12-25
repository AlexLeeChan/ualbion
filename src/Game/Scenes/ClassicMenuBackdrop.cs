using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;

namespace UAlbion.Game.Scenes;

/// <summary>
/// Behind the main menu there is one of eight pictures, another one each time, with the version below and the empty stone slab under it
/// (Main_menu_ModInit, Main_menu_DisInit)
/// </summary>
public class ClassicMenuBackdrop : GameComponent
{
    const int PictureCount = 8;
    const DrawLayer Layer = (DrawLayer)0x2F0; // Below the interface
    static readonly Rectangle Area = new(0, 0, UiConstants.UiExtents.Width, UiConstants.StatusBarExtents.Y);

    protected override void Subscribed()
    {
        RemoveAllChildren();
        AttachChild(new ScreenPicture(ScreenPicture.BuildArea(Resolve<ICommonColors>(), CommonColor.Black1, Layer), null));

        int number = TryResolve<IRandom>()?.Generate(PictureCount) ?? 0;
        var picture = (SpriteId)(Base.Picture)((int)Base.Picture.MenuBackground1 + number);
        if (Assets.LoadTexture(picture) is { } texture)
        {
            Vector2 size = texture.LogicalSize();
            Add(picture, 1, 0, new Rectangle((int)(Area.Width - size.X) / 2, (int)(Area.Height - size.Y) / 2, (int)size.X, (int)size.Y), true);
        }

        foreach (var place in (Rectangle[])[UiConstants.StatusBarExtents, .. PictureSides.Mirror(UiConstants.StatusBarExtents)])
            Add((SpriteId)Base.UiBackground.Slab, 2, 1, place, false);
        AttachChild(new VersionText());
    }

    void Add(SpriteId id, int order, int frame, Rectangle place, bool goesOn) => AttachChild(new ScreenPicture(
        new Sprite(id, Layer + (ushort)order, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.TopLeft) { Frame = frame },
        place,
        goesOn));

    sealed class VersionText : Dialog
    {
        public VersionText() : base(DialogPositioning.TopLeft)
        {
            var version = typeof(VersionText).Assembly.GetName().Version;
            string text = version == null ? "UAlbion" : $"UAlbion {version.Major}.{version.Minor}.{version.Build}";
            AttachChild(new FixedPosition(new Rectangle(5, Area.Height - 15, 200, 10), new SimpleText(text)));
        }
    }
}
