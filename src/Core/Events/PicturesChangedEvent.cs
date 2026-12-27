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

    /// <summary>Also what may come later, e.g. in a fight</summary>
    public bool IsAnnounced { get; init; }
}

/// <summary>All pictures are there. Whatever is put together from several of them should be put together now, also for the other set, and be given to the store</summary>
public class PrepareMapPicturesEvent : EngineEvent, IVerboseEvent;
