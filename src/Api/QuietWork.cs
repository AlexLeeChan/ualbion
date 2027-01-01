using System;
using System.Threading;

namespace UAlbion.Api;

/// <summary>For work that nobody waits for: the thread of the game comes first, also if the PC has much to do</summary>
public static class QuietWork
{
    const int LongestPause = 5000; // In ms. Whatever happens to whoever has asked for it
    static readonly ManualResetEventSlim Free = new(true);

    /// <summary>The player waits for something: nothing new is begun until Resume</summary>
    public static void Pause() => Free.Reset();
    public static void Resume() => Free.Set();

    /// <summary>Before each piece of work that nobody waits for</summary>
    public static void WaitWhilePaused(CancellationToken token) => Free.Wait(LongestPause, token);

    public static void Do(bool isQuiet, Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var thread = Thread.CurrentThread;
        var before = thread.Priority;
        if (isQuiet) thread.Priority = ThreadPriority.Lowest;
        try { work(); }
        finally { thread.Priority = before; } // It goes back to the others
    }
}
