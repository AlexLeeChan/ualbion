using System;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Formats;
using UAlbion.Game.Events;

namespace UAlbion.Game;

public abstract class GameComponent : Component
{
    protected IAssetManager Assets => Resolve<IAssetManager>();

    /// <summary>
    /// What happens again and again isn't written into the log. If it has to wait for something, e.g. a text or a film, then only until there: by then
    /// other things happen as well, and this one may never go on.
    /// </summary>
    protected AlbionTask RaiseQuietly(IEvent e)
    {
        var exchange = Exchange; // The party may leave this map meanwhile
        exchange.Raise(new SetLogLevelEvent(LogLevel.Warning), this);
        try { return exchange.RaiseA(e, this); }
        finally { exchange.Raise(new SetLogLevelEvent(LogLevel.Info), this); }
    }

    protected async AlbionTask WithFrozenClock<T>(T context, Func<T, AlbionTask> func)
    {
        var wasClockRunning = Resolve<IClock>()?.IsRunning ?? false;
        if (wasClockRunning)
            Raise(StopClockEvent.Instance);

        await func(context);

        if (wasClockRunning && Exchange != null) // Another game could have been loaded, its clock is none of our business
            Raise(StartClockEvent.Instance);
    }
}

public abstract class GameServiceComponent<T> : ServiceComponent<T>
{
    protected IAssetManager Assets => Resolve<IAssetManager>();

    protected async AlbionTask WithFrozenClock<TContext>(TContext context, Func<TContext, AlbionTask> func)
    {
        var wasClockRunning = Resolve<IClock>()?.IsRunning ?? false;
        if (wasClockRunning)
            Raise(StopClockEvent.Instance);

        await func(context);

        if (wasClockRunning && Exchange != null) // Another game could have been loaded, its clock is none of our business
            Raise(StartClockEvent.Instance);
    }
}