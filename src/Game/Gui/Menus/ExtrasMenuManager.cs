using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Game.Events;

namespace UAlbion.Game.Gui.Menus;

/// <summary>
/// Global handler for <see cref="ShowExtrasMenuEvent"/> ("extras"): toggles the Extras /
/// customisation menu as a modal over whatever scene is currently active. Opening it in-world
/// (via the bound hotkey) lets the graphics toggles be previewed live; the same menu is also
/// reachable from the main menu's Extras button. The world stands still meanwhile.
/// </summary>
public class ExtrasMenuManager : Component
{
    ModernExtrasMenu _menu;
    bool _wasClockRunning;

    public ExtrasMenuManager()
    {
        On<ShowExtrasMenuEvent>(_ => Toggle());
        On<SessionEndingEvent>(_ => _wasClockRunning = false); // The clock of another game is none of our business
    }

    void Toggle()
    {
        if (_menu != null)
        {
            _menu.Remove();
            OnClosed();
            return;
        }

        _wasClockRunning = TryResolve<IClock>()?.IsRunning ?? false;
        if (_wasClockRunning)
            Raise(StopClockEvent.Instance);

        _menu = new ModernExtrasMenu();
        _menu.Closed += (_, _) => OnClosed(); // With another screen as well, and before that asks whether the clock is running
        Exchange.Attach(_menu);
    }

    void OnClosed()
    {
        _menu = null;
        if (_wasClockRunning)
            Raise(StartClockEvent.Instance);
        _wasClockRunning = false;
    }
}
