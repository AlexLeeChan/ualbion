using UAlbion.Api.Eventing;

namespace UAlbion.Core.Events;

[Event("e:gc", "Force a Gen3 garbage collection")]
public class GarbageCollectionEvent : EngineEvent
{
    /// <summary>Windows gets the memory back as well. That takes longer, a tenth of a second</summary>
    public bool IsThorough { get; init; }
}
