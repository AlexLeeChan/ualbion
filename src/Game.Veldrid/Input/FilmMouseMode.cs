using UAlbion.Api.Eventing;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Game.Events;
using Veldrid.Sdl2;

namespace UAlbion.Game.Veldrid.Input;

/// <summary>While a film is running there is nothing to click on, but some can be ended that way</summary>
public class FilmMouseMode : Component
{
    public FilmMouseMode() => On<MouseInputEvent>(e =>
    {
        if (e.CheckMouse(MouseButton.Left, true) || e.CheckMouse(MouseButton.Right, true))
            Raise(new SkipFilmEvent(true));
    });
}
