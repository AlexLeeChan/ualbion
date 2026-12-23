using UAlbion.Api.Eventing;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game;

public interface IEventActionManager
{
    /// <summary>
    /// Ask all interested event sets about an action, and do the deed unless one of them forbids it.
    /// Returns true if the deed was done and succeeded.
    /// </summary>
    AlbionTask<bool> Perform(EventAction action);
}
