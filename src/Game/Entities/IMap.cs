using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities;

public interface IMap : IComponent
{
    MapId MapId { get; }
    MapType MapType { get; }
    Vector3 TileSize { get; }
    float BaseCameraHeight { get; }
    IMapData MapData { get; }
    ///<summary>A monster or the like sees the party. Then nobody can rest or wait</summary>
    bool IsPartyWatched => false;
    Direction PartyDirection { get; } // Where the leader is looking

    /// <summary>The square of the party. During a step it is already the one that is being entered, also while the leader is still drawn on the way.</summary>
    (int X, int Y) PartyPosition { get; }
}