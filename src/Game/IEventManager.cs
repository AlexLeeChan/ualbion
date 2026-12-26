using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Diag;

namespace UAlbion.Game;

public interface IEventManager
{
    EventContext CurrentDebugContext { get; }
    int CurrentDebugContextIndex { get; set; }
    IReadOnlyList<EventContext> Contexts { get; }
    IReadOnlyList<Breakpoint> Breakpoints { get; }
    void AddBreakpoint(Breakpoint bp);
    void RemoveBreakpoint(int index);
    void ContinueExecution(EventContext context);
    void SingleStep(EventContext context);
}

public static class EventManagerExtensions
{
    /// <summary>Is a scene running that is led by a script (In_Script)?</summary>
    public static bool IsInScript(this IEventManager manager) => manager?.Contexts.Any(x => x.EventSet is ScriptEventSet) == true;
}