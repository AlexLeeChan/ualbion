using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities.Map2D;

public class PlayerMovementState : IMovementState
{
    public AssetId Id => (PartyMemberId)Base.PartyMember.Tom;
    public bool NoClip { get; set; } // For testing
    public bool IgnoresObstacles => NoClip;
    public int TravelMode => 0;
    public bool AvoidsChairs => true;
    public ushort X { get; set; }
    public ushort Y { get; set; }
    public ushort MoveToX { get; set; }
    public ushort MoveToY { get; set; }
    public float PixelX { get; set; }
    public float PixelY { get; set; }
    public int StartTick { get; set; }
    public int MovementTick { get; set; }
    public Direction FacingDirection { get; set; }
    public bool HasTarget { get; set; }
    public int Pause { get; set; }
    public Direction SlideDirection { get; set; } = Direction.Unchanged;
    public Direction WayBack { get; set; } = Direction.Unchanged;
    public SitMode Posture { get; set; }
}