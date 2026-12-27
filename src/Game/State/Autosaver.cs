using UAlbion.Api.Eventing;
using UAlbion.Game.Events;

namespace UAlbion.Game.State;

/// <summary>
/// QoL: writes an autosave whenever a map finishes loading (map transitions, including
/// the map a save was just loaded on). It waits for the clock, which stands still while
/// the event chains of the map are running: they are skipped when the game is loaded, so
/// a save from the middle of them would lose the rest. Slot 98 is reserved for the autosave and
/// 99 for the quicksave (bound to Ctrl+F5 / Ctrl+F9 in mods/Common/input.json).
/// </summary>
public class Autosaver : Component
{
    public const ushort AutosaveSlot = 98;

    bool _isDue;
    public ushort Slot { get; init; } = AutosaveSlot;

    public Autosaver()
    {
        On<MapInitEvent>(_ => _isDue = true);
        On<FastClockEvent>(_ =>
        {
            if (!_isDue)
                return;

            var state = TryResolve<IGameState>();
            if (state is { Loaded: true, CanSave: false }) // Later
                return;

            _isDue = false;
            if (state == null || !state.Loaded)
                return;
            Enqueue(new SaveGameEvent(Slot, "Autosave") { IsAutomatic = true });
        });
    }
}
