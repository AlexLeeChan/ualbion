using UAlbion.Config;
using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Formats.Assets;

public interface IMovementState
{
    AssetId Id { get; }
    bool IgnoresObstacles { get; }
    /// <summary>Who doesn't go on foot has marks of his own on the squares, 0 or 1</summary>
    int TravelMode { get; }
    /// <summary>The party and those who hunt it never sit down</summary>
    bool AvoidsChairs { get; }
    ushort X { get; set; }
    ushort Y { get; set; }
    ushort MoveToX { get; set; }
    ushort MoveToY { get; set; }
    float PixelX { get; set; }
    float PixelY { get; set; }
    int StartTick { get; set; }
    int MovementTick { get; set; }
    Direction FacingDirection { get; set; }
    bool HasTarget { get; set; }
    /// <summary>Ticks until he can do something again</summary>
    int Pause { get; set; }
    /// <summary>To which side the last step went around something, <see cref="Direction.Unchanged"/> if it went where it should</summary>
    Direction SlideDirection { get; set; }
    /// <summary>Nobody goes back there while he is on his way around something</summary>
    Direction WayBack { get; set; }
    /// <summary>Only for large figures</summary>
    SitMode Posture { get; set; }
}