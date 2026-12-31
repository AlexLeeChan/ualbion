using System;
using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game;

public class GameClock : ServiceComponent<IClock>, IClock
{
    const int MaxTicksPerFrame = 4;
    const long TicksPerStep = GameTime.SecondsPerStep * TimeSpan.TicksPerSecond;
    readonly List<(AlbionTaskCore Task, float ExpiryTimeSeconds)> _activeTimers = [];
    readonly SetTimeEvent _setTimeEvent = new();
    readonly CycleCacheEvent _cycleCacheEvent = new();
    readonly FastClockEvent _fastClockEvent = new(1);

    // An event chain that somebody sets off in the middle of a scene has a scene of its own, and the first one waits for it
    readonly Stack<PendingUpdate> _updates = [];
    float _elapsedTimeThisGameFrame;
    int _stoppedFrames;
    int _totalFastTicks;
    float _stoppedMs;
    bool _isRunning;
    bool _isOver;

    sealed class PendingUpdate(int ticks)
    {
        public AlbionTaskCore Task { get; } = new("GameClock.GameUpdateEvent");
        public int Ticks { get; set; } = ticks;
    }

    public GameClock()
    {
        On<StartClockEvent>(_ => IsRunning = !_isOver);
        On<StopClockEvent>(_ => IsRunning = false);
        On<ToggleClockEvent>(_ => IsRunning = !IsRunning);
        On<EngineUpdateEvent>(OnEngineUpdate);
        On<GameOverEvent>(_ => // Whoever has stopped the clock before may still want it to go on, e.g. the menu at the bed
        {
            _isOver = true;
            IsRunning = false;
        });
        On<SessionEndingEvent>(_ =>
        {
            _isOver = false;
            // Otherwise the clock of the next game would stop when the update is over
            _updates.Clear();
            IsRunning = false;
        });
        OnAsync<WallClockTimerEvent>(StartTimer);

        OnAsync<GameUpdateEvent>(e =>
        {
            if (IsRunning) { Warn($"Ignoring {e} - clock paused"); return AlbionTask.CompletedTask; }

            // Behind pictures and animations the map stands still (Script_MainLoop)
            if (_isOver || e.Cycles <= 0 || TryResolve<IVideoManager>() is { IsMapFrozen: true })
                return AlbionTask.CompletedTask;

            GameTrace.Log.ClockUpdating(e.Cycles);
            var update = new PendingUpdate(e.Cycles * ReadVar(V.Game.Time.FastTicksPerUpdate));
            _updates.Push(update);
            IsRunning = true;
            return update.Task.UntypedTask;
        });
    }

    public float ElapsedTime { get; private set; }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (_isRunning == value)
                return;

            if (value)
            {
                GameTrace.Log.ClockStart(_stoppedFrames, _stoppedMs);
                _stoppedFrames = 0;
                _stoppedMs = 0;
            }
            else GameTrace.Log.ClockStop();

            _isRunning = value;
        }
    }

    AlbionTask StartTimer(WallClockTimerEvent e)
    {
        var atc = new AlbionTaskCore();
        _activeTimers.Add((atc, ElapsedTime + e.IntervalSeconds));
        return atc.UntypedTask;
    }

    void OnEngineUpdate(EngineUpdateEvent e)
    {
        ElapsedTime += e.DeltaSeconds;

        for (int i = 0; i < _activeTimers.Count; i++)
        {
            if (ElapsedTime < _activeTimers[i].ExpiryTimeSeconds)
                continue;

            var task = _activeTimers[i].Task;
            _activeTimers.RemoveAt(i);
            i--;

            task.Complete();
        }

        if (IsRunning)
        {
            var tickDurationSeconds = 1.0f / ReadVar(V.Game.Time.FastTicksPerSecond);
            var state = Resolve<IGameState>();
            if (state != null)
            {
                var lastGameTime = state.Time;
                // After a picture that has taken long the clock of the game goes on no further than those who walk, see below. In the original the time
                // goes by in pictures too. Otherwise people would skip the squares they come to in the meantime, and what happens there
                var newGameTime = lastGameTime.AddSeconds(Math.Min(e.DeltaSeconds, MaxTicksPerFrame * tickDurationSeconds) * ReadVar(GameTime.Speed(TryResolve<IMapManager>()?.Current?.MapType ?? MapType.TwoD)));
                _setTimeEvent.Time = newGameTime;
                ((IComponent) state).Receive(_setTimeEvent, this);

                int time = newGameTime.Day * 10000 + newGameTime.Hour * 100 + newGameTime.Minute;

                // STATE-05: a single large frame delta can cross more than one boundary; fire one
                // event per boundary actually crossed (was a single check firing at most once, so a
                // hitch silently dropped poison/fatigue/buff ticks). Count integer boundaries via
                // floored absolute units; cap the catch-up so a debugger pause can't storm events.
                const int MaxCatchup = 48;
                int minuteBoundaries = (int)((long)(newGameTime - DateTime.MinValue).TotalMinutes - (long)(lastGameTime - DateTime.MinValue).TotalMinutes);
                int hourBoundaries = (int)((long)(newGameTime - DateTime.MinValue).TotalHours - (long)(lastGameTime - DateTime.MinValue).TotalHours);
                int stepBoundaries = (int)((newGameTime - DateTime.MinValue).Ticks / TicksPerStep - (lastGameTime - DateTime.MinValue).Ticks / TicksPerStep);
                int dayBoundaries = (newGameTime.Date - lastGameTime.Date).Days;

                for (int i = 0; i < minuteBoundaries && i < MaxCatchup * 60; i++)
                {
                    GameTrace.Log.MinuteElapsed(time);
                    Raise(MinuteElapsedEvent.Instance);
                }

                for (int i = 0; i < hourBoundaries && i < MaxCatchup; i++)
                {
                    GameTrace.Log.HourElapsed(time);
                    Raise(HourElapsedEvent.Instance);
                }

                for (int i = 0; i < stepBoundaries && i < MaxCatchup; i++)
                    Raise(StepElapsedEvent.Instance);

                for (int i = 0; i < dayBoundaries && i < MaxCatchup; i++)
                {
                    GameTrace.Log.DayElapsed(time);
                    Raise(DayElapsedEvent.Instance);
                }
            }

            _elapsedTimeThisGameFrame += e.DeltaSeconds;
            // If the game was paused for a while don't try and catch up
            if (_elapsedTimeThisGameFrame > MaxTicksPerFrame * tickDurationSeconds)
                _elapsedTimeThisGameFrame = MaxTicksPerFrame * tickDurationSeconds;

            while (_elapsedTimeThisGameFrame >= tickDurationSeconds && IsRunning)
            {
                _elapsedTimeThisGameFrame -= tickDurationSeconds;
                RaiseTick();

                var ticksPerCycle = ReadVar(V.Game.Time.FastTicksPerAssetCacheCycle);
                if ((state?.TickCount ?? 0) % ticksPerCycle == ticksPerCycle - 1)
                    Raise(_cycleCacheEvent);
            }
        }
        else
        {
            _stoppedFrames++;
            _stoppedMs += 1000.0f * e.DeltaSeconds;
        }
    }

    void RaiseTick()
    {
        _updates.TryPeek(out var update);
        if (update is not { Ticks: <= 0 }) // Otherwise only somebody else had to come to an end first, see below
        {
            GameTrace.Log.FastTick(_totalFastTicks++);
            Raise(_fastClockEvent);
            if (update == null)
                return;

            update.Ticks--;
        }

        // Has this tick set off an event chain? Then whoever has asked for the update goes on when the chain is over and the clock runs again
        if (update.Ticks > 0 || !IsRunning || !_updates.TryPeek(out var current) || current != update)
            return;

        _updates.Pop();
        IsRunning = false;
        GameTrace.Log.ClockUpdateComplete();
        update.Task.Complete();
    }
}
