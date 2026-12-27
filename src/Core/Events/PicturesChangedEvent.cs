using System.Collections.Generic;
using UAlbion.Api;
using UAlbion.Api.Eventing;

namespace UAlbion.Core.Events;

/// <summary>
/// The pictures are others now, HD or those of the original: whoever holds one has to fetch it again, and to let go of the old one at once. Their sizes in points of the
/// original stay. Whoever is switched off doesn't hear it, so he must not keep any
/// </summary>
[Event("pictures_changed")] public class PicturesChangedEvent : EngineEvent, IVerboseEvent;

/// <summary>Which pictures are shown now, or will be as soon as this screen is left? They are read beside the game before they are exchanged</summary>
public class PicturesInUseEvent : EngineEvent, IVerboseEvent
{
    public ISet<IAssetId> Ids { get; } = new HashSet<IAssetId>();
}
