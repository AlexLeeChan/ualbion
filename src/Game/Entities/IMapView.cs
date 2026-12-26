using System.Numerics;

namespace UAlbion.Game.Entities;

/// <summary>A part of a 2D map, in its pixels</summary>
public readonly record struct MapArea(Vector2 From, Vector2 To)
{
    public bool Overlaps(MapArea other) => From.X < other.To.X && To.X > other.From.X && From.Y < other.To.Y && To.Y > other.From.Y;
}

/// <summary>What is seen of a 2D map</summary>
public interface IMapView
{
    /// <summary>In our window, above the status bar</summary>
    MapArea Visible { get; }

    /// <summary>What the original would show at this moment, always 360 x 192. Scripts count on it: whoever is beyond it isn't there</summary>
    MapArea Original { get; }
}
