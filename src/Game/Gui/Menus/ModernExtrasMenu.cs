using System;
using UAlbion.Api.Settings;

namespace UAlbion.Game.Gui.Menus;

/// <summary>Modern (native-res) Extras / customisation menu - the opt-in enhancement toggles + gamma,
/// applied live and persisted on OK. Mirrors ExtrasMenu but in the high-res UI.</summary>
public class ModernExtrasMenu : NativeMenuDialog
{
    public ModernExtrasMenu() => DisappearWithScreen(Close);
    protected override string Title => Text(Base.UAlbionString.Extras);

    bool Get(BoolVar v) => ReadVar(v);
    void Set(BoolVar v, bool value) { v.Write(Resolve<ISettings>(), value); }

    protected override void BuildWidgets()
    {
        if (Resolve<UAlbion.Formats.IModApplier>().HasHd)
            AddToggle(Text(Base.UAlbionString.HdGraphics), () => Get(V.User.Gameplay.HdGraphics), _ => Raise(new ToggleHdGraphicsEvent()));

        AddHeader(Heading(Base.UAlbionString.Rendering3D));
        AddToggle(Text(Base.UAlbionString.SmoothTextures), () => Get(V.Game.Graphics.SmoothDungeonTextures), x => Set(V.Game.Graphics.SmoothDungeonTextures, x));
        AddToggle(Text(Base.UAlbionString.HighlightInteractable), () => Get(V.Game.Graphics.HighlightInteractableTiles), x => Set(V.Game.Graphics.HighlightInteractableTiles, x));
        AddToggle(Text(Base.UAlbionString.DistanceFog), () => Get(V.Game.Graphics.DungeonFog), x => Set(V.Game.Graphics.DungeonFog, x));
        AddToggle(Text(Base.UAlbionString.BumpMapping), () => Get(V.Game.Graphics.BumpMapping), x => Set(V.Game.Graphics.BumpMapping, x));

        AddHeader(Heading(Base.UAlbionString.Interface));
        AddToggle(Text(Base.UAlbionString.Minimap3D), () => Get(V.Game.Graphics.Minimap), x => Set(V.Game.Graphics.Minimap, x));
        AddToggle(Text(Base.UAlbionString.ContextMenuReachLimit), () => Get(V.Game.Ui.ContextMenuReachLimit), x => Set(V.Game.Ui.ContextMenuReachLimit, x));
        AddToggle(Text(Base.UAlbionString.ClassicMainMenu), () => Get(V.Game.Ui.ClassicMainMenu), x => Set(V.Game.Ui.ClassicMainMenu, x));

        AddHeader(Heading(Base.UAlbionString.Display));
        AddSlider(Text(Base.UAlbionString.Gamma),
            () => (int)MathF.Round(ReadVar(V.Core.Gfx.Gamma) * 100),
            x => V.Core.Gfx.Gamma.Write(Resolve<ISettings>(), x / 100f),
            50, 250, x => (x / 100f).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));

        AddSpacer();
        AddButton(Text(Base.UAlbionString.Done), () => { Resolve<ISettings>().Save(); Close(); }, primary: true);
    }
}
