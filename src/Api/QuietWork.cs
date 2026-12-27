using System;
using System.Threading;

namespace UAlbion.Api;

/// <summary>For work that nobody waits for: the thread of the game comes first, also if the PC has much to do</summary>
public static class QuietWork
{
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
