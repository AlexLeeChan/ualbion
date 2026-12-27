using System;
using System.Linq;
using System.Collections.Generic;
using UAlbion.Api.Settings;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;

namespace UAlbion.Game.Gui.Menus;

public class OptionsMenu : ModalDialog
{
    public event EventHandler Closed;

    int _musicVolume;
    int _fxVolume;
    int _combatDelay;
    int _combatDetail;
    MapSize _mapSize;
    PeopleSize _peopleSize;
    TurnSpeed _turnSpeed;
    bool _isHd; // As the window shows it

    public OptionsMenu() : base(DialogPositioning.Center)
    {
        DisappearWithScreen(Close);
        On<LanguageChangedEvent>(_ => Build());
        On<FullscreenChangedEvent>(_ => Build()); // Also by the keys
        On<EngineUpdateEvent>(_ =>
        {
            if (_isHd != ReadVar(V.User.Gameplay.HdGraphics) && Resolve<IModApplier>().HasHd)
                Build();
        });
    }

    protected override void Subscribed()
    {
        _musicVolume = ReadVar(V.User.Audio.MusicVolume);
        _fxVolume    = ReadVar(V.User.Audio.FxVolume);
        _combatDelay = ReadVar(V.User.Gameplay.CombatDelay);
        _combatDetail = ReadVar(V.User.Gameplay.CombatDetail);
        _mapSize = MapSizes.Read(ReadVar(V.User.Gameplay.MapSize));
        _peopleSize = PeopleSizes.Read(ReadVar(V.User.Gameplay.PeopleSize));
        _turnSpeed = TurnSpeeds.Read(ReadVar(V.User.Gameplay.TurnSpeed));
        Build();
    }

    void Build()
    {
        RemoveAllChildren();
        var elements = new List<IUiElement> { new Spacing(156, 0) };

        // Only the languages whose texts are there. With one of them there is nothing to choose. Their names need no heading, and there is no room for one: the window is as
        // high as the screen above the status bar
        var languages = Resolve<IModApplier>().AvailableLanguages.ToList();
        if (languages.Count > 1)
        {
            var current = ReadVar(V.User.Gameplay.Language);
            elements.Add(new HorizontalStacker(languages
                .Select(IUiElement (x) => new Button(x.DisplayName) { IsPressed = x.Id == current }.OnClick(() => Raise(new SetLanguageEvent(x.Id))))
                .ToList()));
        }

        bool isFullscreen = ReadVar(V.Core.Ui.Fullscreen);
        var display = Choice(Base.UAlbionString.DisplayMode, isFullscreen ? Base.UAlbionString.Fullscreen : Base.UAlbionString.Windowed, () => Raise(new SetFullscreenEvent(!isFullscreen)));
        IUiElement first = display;
        if (Resolve<IModApplier>().HasHd) // Beside it, there is no room for one more line
        {
            _isHd = ReadVar(V.User.Gameplay.HdGraphics);
            first = new HorizontalStacker(display, new Button($"{Assets.LoadStringSafe(Base.UAlbionString.HdGraphics)}: {Assets.LoadStringSafe(_isHd ? Base.UAlbionString.On : Base.UAlbionString.Off)}").OnClick(() => Raise(new ToggleHdGraphicsEvent())));
        }

        elements.AddRange([
            // One line for each, there is no room for more
            first,
            Choice(Base.UAlbionString.MapSize, Base.UAlbionString.MapSizeSmall + (int)_mapSize, () => _mapSize = MapSizes.Next(_mapSize)),
            Choice(Base.UAlbionString.PeopleSize, Base.UAlbionString.PeopleSizeOriginal + (int)_peopleSize, () => _peopleSize = PeopleSizes.Next(_peopleSize)),
            Choice(Base.UAlbionString.TurnSpeed, Base.UAlbionString.TurnSpeedNormal + (int)_turnSpeed, () => _turnSpeed = TurnSpeeds.Next(_turnSpeed)),
            new Spacing(0, 2),
            new Label(Base.SystemText.Options_MusicVolume),
            new Slider(() => _musicVolume, x => _musicVolume = x, 0, 127),
            new Label(Base.SystemText.Options_FXVolume),
            new Slider(() => _fxVolume, x => _fxVolume = x, 0, 127),
            new Label(Base.SystemText.Options_CombatDetailLevel),
            new Slider(() => _combatDetail, x => _combatDetail = x, 1, 5),
            new Label(Base.SystemText.Options_CombatTextDelay),
            new Slider(() => _combatDelay, x => _combatDelay = x, 1, 50),
            new Button(Base.SystemText.MsgBox_OK).OnClick(SaveAndClose)
        ]);

        AttachChild(new DialogFrame(new VerticalStacker(elements)));
    }

    /// <summary>Shows what is chosen. The next one with every click</summary>
    Button Choice(Base.UAlbionString name, Base.UAlbionString value, Action next) =>
        new Button($"{Assets.LoadStringSafe(name)}: {Assets.LoadStringSafe(value)}").OnClick(() =>
        {
            next();
            Build();
        });

    void SaveAndClose()
    {
        var settings = Resolve<ISettings>();
        V.User.Audio.MusicVolume.Write(settings, _musicVolume);
        V.User.Audio.FxVolume.Write(settings, _fxVolume);
        V.User.Gameplay.CombatDelay.Write(settings, _combatDelay);
        V.User.Gameplay.CombatDetail.Write(settings, _combatDetail);
        V.User.Gameplay.MapSize.Write(settings, (int)_mapSize);
        V.User.Gameplay.PeopleSize.Write(settings, (int)_peopleSize);
        V.User.Gameplay.TurnSpeed.Write(settings, (int)_turnSpeed);
        settings.Save();
        Close();
    }

    void Close()
    {
        Closed?.Invoke(this, EventArgs.Empty);
        Remove();
    }
}
