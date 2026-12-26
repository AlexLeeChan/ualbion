using UAlbion.Api.Eventing;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Game.Events;
using Veldrid.Sdl2;

namespace UAlbion.Game.Veldrid.Input;

/// <summary>
/// While a film is running there is nothing to click on, any button ends it. Only when it is released: so the whole click belongs to the film, and nothing behind it gets
/// a part of it. A button that was held before the film began does nothing
/// </summary>
public class FilmMouseMode : Component
{
    const double SecondsAfterFocus = 0.3; // The click that brings the window to the front is for the window
    MouseButton _pressed;
    double _blind;

    public FilmMouseMode()
    {
        On<FocusGainedEvent>(_ => _blind = SecondsAfterFocus);
        On<MouseInputEvent>(OnInput);
    }

    protected override void Subscribed() => (_pressed, _blind) = (default, 0);

    void OnInput(MouseInputEvent e)
    {
        // ReSharper disable once ForCanBeConvertedToForeach
        for (int i = 0; i < e.MouseEvents.Count; i++)
        {
            var button = e.MouseEvents[i];
            if (button.Down)
            {
                if (_blind <= 0)
                    _pressed |= button.MouseButton;
            }
            else if ((_pressed & button.MouseButton) != 0)
            {
                Raise(new SkipFilmEvent());
                return; // One click, one film
            }
        }

        _blind -= e.DeltaSeconds;
    }
}
