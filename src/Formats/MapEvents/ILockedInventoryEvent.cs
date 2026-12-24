using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Formats.MapEvents;

public interface ILockedInventoryEvent : IBranchingEvent
{
    byte PickDifficulty { get; }
    ItemId Key { get; }
    /// <summary>When the party stands in front of the lock, 255 = none</summary>
    byte OpenedText { get; }
    /// <summary>When the lock is open: a door that has just been opened, or whenever an open chest is looked into</summary>
    byte UnlockedText { get; }
}