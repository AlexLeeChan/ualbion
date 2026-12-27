using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game;

public class ScriptManager : GameComponent
{
    public ScriptManager()
    {
        OnAsync<DoScriptEvent>(Run);
        OnAsync<DoEventChainEvent>(RunChain);
        On<DumpScriptEvent>(Dump);
    }

    // Scripts refer to the event chains of the current map by number. This is how party members join and leave
    // in the middle of a scene. It also works for chains that have been switched off for the player.
    AlbionTask RunChain(DoEventChainEvent e)
    {
        var map = Resolve<IMapManager>().Current?.MapData;
        if (map == null || e.EventChainId < 0 || e.EventChainId >= map.Chains.Count || map.Chains[e.EventChainId] >= map.Events.Count)
        {
            Error($"There is no event chain {e.EventChainId} on {map?.Id}");
            return AlbionTask.CompletedTask;
        }

        var source = new EventSource(map.Id, TriggerType.Default);
        return RaiseA(new TriggerChainEvent(map, map.Chains[e.EventChainId], source) { IgnoreDisabled = true });
    }

    async AlbionTask Run(DoScriptEvent doScriptEvent)
    {
        var mapManager = Resolve<IMapManager>();

        var events = Assets.LoadScript(doScriptEvent.ScriptId);
        if (events == null)
        {
            Error($"Could not load script {doScriptEvent.ScriptId}");
            return;
        }

        if (events.Count == 0)
            return;

        var nodes = new EventNode[events.Count];

        // Create, link and add all the nodes.
        for (ushort i = 0; i < events.Count;     i++) nodes[i] = new EventNode(i, Translate(events[i]));
        for (ushort i = 0; i < events.Count - 1; i++) nodes[i].Next = nodes[i + 1];

        // The texts belong to whatever started the script: an NPC, an item or the map
        var textSource = (Context as EventContext)?.EventSet?.StringSetId ?? mapManager.Current.MapId.ToMapText();
        var set = new ScriptEventSet(doScriptEvent.ScriptId, textSource, nodes);
        var source = new EventSource(mapManager.Current.MapId, TriggerType.Default); // TODO: Is there a better trigger type for this?
        var trigger = new TriggerChainEvent(set, 0, source);
        var context = Context as EventContext;
        if (events.Any(x => x is PlayAnimationEvent or StartAnimEvent))
            Raise(new SceneViewEvent());

        await RaiseA(trigger);

        // If the script took the party to another map, then the rest of the chain that started it is void.
        if (context != null && Exchange == null)
            context.Node = null;

        if (Exchange == null) // Belongs to the previous map
            return;

        // A script leaves nothing behind that it held on to
        Raise(new ScriptEndedEvent());
        Raise(new CameraUnlockEvent());
        Raise(new ReleaseNpcsEvent());
    }

    /// <summary>The same words mean squares when the game itself moves the camera, and pixels in scripts</summary>
    static IEvent Translate(IEvent e) => e switch
    {
        CameraJumpEvent jump => new SceneCameraJumpEvent(jump.X, jump.Y),
        CameraMoveEvent move => new SceneCameraMoveEvent(move.X, move.Y),
        _ => e
    };

    void Dump(DumpScriptEvent dumpScriptEvent)
    {
        var events = Assets.LoadScript(dumpScriptEvent.ScriptId);
        int i = 0;
        foreach (var e in events)
        {
            Info(e.ToString());
            TraceLog.Emit("script_event", ("script", dumpScriptEvent.ScriptId), ("n", i++), ("event", e?.ToString() ?? ""));
        }
    }
}

[Event("dump_script")]
public class DumpScriptEvent : GameEvent
{
    public DumpScriptEvent(ScriptId scriptId) => ScriptId = scriptId;
    [EventPart("id")] public ScriptId ScriptId { get; }
}
