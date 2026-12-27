using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Save;

namespace UAlbion.Game.Events;

public record EventVisitedEvent(VisitedEvent Visited) : EventRecord, IVerboseEvent;