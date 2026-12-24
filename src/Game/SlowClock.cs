using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Game.Events;

namespace UAlbion.Game;

/// <summary>
/// The pace of cycling colours and of the animations on maps. Each map has its own (Update_map_stuff): a picture of the original lasts
/// 3 ticks and counts for 4, and whenever the sum is above the number of the map everything goes one step further.
/// </summary>
public class SlowClock : Component
{
    const int TicksPerPicture = 3;
    const int UnitsPerPicture = 4;
    const int DefaultPeriod = 5;
    const int Never = 150; // From here on nothing moves
    int _units;
    readonly List<(AlbionTaskCore Task, int ExpiryTickCount)> _activeTimers = [];
    readonly SlowClockEvent _event = new();
    int _ticks;
    int _slowTicks;

    public SlowClock()
    {
        On<FastClockEvent>(OnUpdate);
        OnAsync<SlowClockTimerEvent>(e =>
        {
            var atc = new AlbionTaskCore();
            _activeTimers.Add((atc, _slowTicks + e.SlowTicks));
            return atc.UntypedTask;
        });
    }

    void OnUpdate(FastClockEvent updateEvent)
    {
        int period = TryResolve<IMapManager>()?.Current?.MapData?.FrameRate ?? 0;
        if (period == 0)
            period = DefaultPeriod;

        _ticks += updateEvent.Frames;
        while (_ticks >= TicksPerPicture)
        {
            _ticks -= TicksPerPicture;
            _units += UnitsPerPicture;
            if (period >= Never || _units <= period)
                continue;

            while (_units > period)
                _units -= period;

            GameTrace.Log.SlowTick(_slowTicks++);
            Raise(_event);

            for (int i = 0; i < _activeTimers.Count; i++)
            {
                if (_slowTicks < _activeTimers[i].ExpiryTickCount)
                    continue;

                var task = _activeTimers[i].Task;
                _activeTimers.RemoveAt(i);
                i--;

                task.Complete();
            }
        }
    }
}
