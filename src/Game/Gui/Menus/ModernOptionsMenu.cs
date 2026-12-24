using System.Linq;
using UAlbion.Api.Settings;
using UAlbion.Formats;
using UAlbion.Game.Events;

namespace UAlbion.Game.Gui.Menus;

/// <summary>Modern (native-res) Options menu - language, audio volumes and combat-text delay,
/// applied live and persisted on OK. Mirrors the classic OptionsMenu in the high-res UI.</summary>
public class ModernOptionsMenu : NativeMenuDialog
{
    protected override string Title => Text(Base.SystemText.MainMenu_Options);

    protected override void BuildWidgets()
    {
        AddHeader(Heading(Base.UAlbionString.Audio));
        AddSlider(Text(Base.SystemText.Options_MusicVolume), () => ReadVar(V.User.Audio.MusicVolume), x => Raise(new SetMusicVolumeEvent(x)), 0, 127);
        AddSlider(Text(Base.SystemText.Options_FXVolume), () => ReadVar(V.User.Audio.FxVolume), x => Raise(new SetFxVolumeEvent(x)), 0, 127);

        AddHeader(Heading(Base.UAlbionString.Gameplay));
        AddSlider(Text(Base.SystemText.Options_CombatTextDelay), () => ReadVar(V.User.Gameplay.CombatDelay), x => Raise(new SetCombatDelayEvent(x)), 1, 50);
        AddSlider(Text(Base.SystemText.Options_CombatDetailLevel), () => ReadVar(V.User.Gameplay.CombatDetail), x => V.User.Gameplay.CombatDetail.Write(Resolve<ISettings>(), x), 1, 5);
        AddToggle(Text(Base.UAlbionString.OriginalFaults), () => ReadVar(V.User.Gameplay.OriginalFaults), x => V.User.Gameplay.OriginalFaults.Write(Resolve<ISettings>(), x));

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
