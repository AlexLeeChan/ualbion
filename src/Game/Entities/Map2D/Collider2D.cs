using System;
using UAlbion.Api.Eventing;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>For all those who only want to know whether a square is free, see <see cref="Walk2D"/></summary>
public class Collider2D(IGround2D ground) : Component, IMovementCollider
{
    readonly IGround2D _ground = ground ?? throw new ArgumentNullException(nameof(ground));
    readonly PlayerMovementState _probe = new();

    protected override void Subscribed() => Resolve<ICollisionManager>()?.Register(this);
    protected override void Unsubscribed() => Resolve<ICollisionManager>()?.Unregister(this);

    /// <summary>For the party, on the way from one square to one of its neighbours. From a square to itself: can it stand there?</summary>
    public bool IsOccupied(int fromX, int fromY, int toX, int toY)
    {
        if (fromX is < 0 or > ushort.MaxValue || fromY is < 0 or > ushort.MaxValue)
            return true;

        (_probe.X, _probe.Y) = ((ushort)fromX, (ushort)fromY);
        return !Walk2D.IsFree(_ground, _probe, Math.Sign(toX - fromX), Math.Sign(toY - fromY));
    }
}
