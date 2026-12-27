using System.Linq;
using UAlbion.Api.Settings;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;

namespace UAlbion.Game.Gui.Menus;

/// <summary>Modern (native-res) Options menu - language, audio volumes and combat-text delay,
/// applied live and persisted on OK. Mirrors the classic OptionsMenu in the high-res UI.</summary>
public class ModernOptionsMenu : NativeMenuDialog
{
    protected override string Title => Text(Base.SystemText.MainMenu_Options);

    public ModernOptionsMenu()
    {
        DisappearWithScreen(Close);
        On<FullscreenChangedEvent>(_ => Rebuild()); // Also by the keys
    }

    protected override void BuildWidgets()
    {
        bool isFullscreen = ReadVar(V.Core.Ui.Fullscreen);
        AddHeader(Heading(Base.UAlbionString.Display));
        AddButton($"{Text(Base.UAlbionString.DisplayMode)}: {Text(isFullscreen ? Base.UAlbionString.Fullscreen : Base.UAlbionString.Windowed)}", () => Raise(new SetFullscreenEvent(!isFullscreen)));
        if (Resolve<IModApplier>().HasHd)
            AddToggle(Text(Base.UAlbionString.HdGraphics), () => ReadVar(V.User.Gameplay.HdGraphics), _ => Raise(new ToggleHdGraphicsEvent()));
        var mapSize = MapSizes.Read(ReadVar(V.User.Gameplay.MapSize));
        AddButton($"{Text(Base.UAlbionString.MapSize)}: {Text(Base.UAlbionString.MapSizeSmall + (int)mapSize)}", () =>
        {
            V.User.Gameplay.MapSize.Write(Resolve<ISettings>(), (int)MapSizes.Next(mapSize));
            Rebuild();
        });
        var peopleSize = PeopleSizes.Read(ReadVar(V.User.Gameplay.PeopleSize));
        AddButton($"{Text(Base.UAlbionString.PeopleSize)}: {Text(Base.UAlbionString.PeopleSizeOriginal + (int)peopleSize)}", () =>
        {
            V.User.Gameplay.PeopleSize.Write(Resolve<ISettings>(), (int)PeopleSizes.Next(peopleSize));
            Rebuild();
        });
        var turnSpeed = TurnSpeeds.Read(ReadVar(V.User.Gameplay.TurnSpeed));
        AddButton($"{Text(Base.UAlbionString.TurnSpeed)}: {Text(Base.UAlbionString.TurnSpeedNormal + (int)turnSpeed)}", () =>
        {
            V.User.Gameplay.TurnSpeed.Write(Resolve<ISettings>(), (int)TurnSpeeds.Next(turnSpeed));
            Rebuild();
        });

        AddHeader(Heading(Base.UAlbionString.Audio));
        AddSlider(Text(Base.SystemText.Options_MusicVolume), () => ReadVar(V.User.Audio.MusicVolume), x => Raise(new SetMusicVolumeEvent(x)), 0, 127);
        AddSlider(Text(Base.SystemText.Options_FXVolume), () => ReadVar(V.User.Audio.FxVolume), x => Raise(new SetFxVolumeEvent(x)), 0, 127);

        AddHeader(Heading(Base.UAlbionString.Gameplay));
        AddSlider(Text(Base.SystemText.Options_CombatTextDelay), () => ReadVar(V.User.Gameplay.CombatDelay), x => Raise(new SetCombatDelayEvent(x)), 1, 50);
        AddSlider(Text(Base.SystemText.Options_CombatDetailLevel), () => ReadVar(V.User.Gameplay.CombatDetail), x => V.User.Gameplay.CombatDetail.Write(Resolve<ISettings>(), x), 1, 5);

        // Only those whose texts are there. With one of them there is nothing to choose
        var languages = Resolve<IModApplier>().AvailableLanguages.ToList();
        if (languages.Count > 1)
        {
            var current = languages.FindIndex(x => x.Id == ReadVar(V.User.Gameplay.Language));
            AddHeader(Heading(Base.UAlbionString.LanguageLabel));
            AddButton(current < 0 ? "?" : languages[current].DisplayName, () => Raise(new SetLanguageEvent(languages[(current + 1) % languages.Count].Id)));
        }

        AddSpacer();
        AddButton(Text(Base.UAlbionString.Done), () => { Resolve<ISettings>().Save(); Close(); }, primary: true);
    }
}
