using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Labyrinth;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>For those who move: who is in the way?</summary>
public interface INpcBodies
{
    /// <summary>The one who is moving at the moment, he isn't in his own way</summary>
    Npc3D Mover { get; set; }
    IEnumerable<Npc3D> All { get; }
    bool Hits(ObjectGroup group, Vector2 position, Vector2 from, Vector2 goal, int collisionClass);
}

/// <summary>
/// People and monsters are in the way as well: the solid objects of their group, wherever they are at the moment
/// (last part of Try_3D_move). A field never becomes impassable because somebody stands there, walks are planned regardless.
/// </summary>
public class NpcBodyCollider3D(
    Dictionary<int, Npc3D> npcs,
    LabyrinthData labyrinth) : ServiceComponent<INpcBodies>, INpcBodies, IMovementCollider
{
    readonly Dictionary<int, Npc3D> _npcs = npcs ?? throw new ArgumentNullException(nameof(npcs));
    readonly LabyrinthData _labyrinth = labyrinth ?? throw new ArgumentNullException(nameof(labyrinth));

    public Npc3D Mover { get; set; }
    public IEnumerable<Npc3D> All => _npcs.Values;

    protected override void Subscribed()
    {
        base.Subscribed();
        Resolve<ICollisionManager>()?.Register(this);
    }

    protected override void Unsubscribed()
    {
        Resolve<ICollisionManager>()?.Unregister(this);
        base.Unsubscribed();
    }

    public bool Hits(ObjectGroup group, Vector2 position, Vector2 from, Vector2 goal, int collisionClass) =>
        group != null && Hits(group, _labyrinth, position, from, goal, collisionClass, ReadVar(V.User.Gameplay.OriginalFaults));

    public bool IsOccupied(int fromX, int fromY, int toX, int toY) => false;
    public bool IsTileBlocked(int tileX, int tileY, int collisionClass) => false;

    public bool HitsObjectAt(float posX, float posZ, int collisionClass) => IsInTheWay(float.NaN, float.NaN, posX, posZ, collisionClass);
    public bool IsInTheWay(float fromX, float fromZ, float toX, float toZ, int collisionClass)
    {
        bool original = ReadVar(V.User.Gameplay.OriginalFaults);
        foreach (var npc in _npcs.Values)
            if (npc != Mover && npc.IsPresent && npc.Group is { } group && Hits(group, _labyrinth, npc.Position, new Vector2(fromX, fromZ), new Vector2(toX, toZ), collisionClass, original))
                return true;

        return false;
    }

    /// <param name="group">What the person consists of</param>
    /// <param name="labyrinth">Holds the sizes</param>
    /// <param name="position">Middle of the person, in fields to the east and south</param>
    /// <param name="from">Where the mover is now, NaN = nowhere yet</param>
    /// <param name="goal">The point in question</param>
    /// <param name="collisionClass">Of whoever wants to go there</param>
    /// <param name="original">
    /// The original adds the way to the person instead of subtracting it. In the field of somebody who stands in the middle his
    /// body has half its size, and a second one hangs on the border of the field in front of him.
    /// </param>
    public static bool Hits(ObjectGroup group, LabyrinthData labyrinth, Vector2 position, Vector2 from, Vector2 goal, int collisionClass, bool original)
    {
        var way = goal - position;
        if (MathF.Abs(way.X) >= 1 || MathF.Abs(way.Y) >= 1)
            return false;

        // In the group of the person, to the east and north
        Vector2 local(Vector2 p)
        {
            var (dx, dy) = (p.X - position.X, position.Y - p.Y);
            return labyrinth.EffectiveWallWidth * (original
                ? new Vector2(p.X - MathF.Floor(p.X) + dx, MathF.Floor(p.Y) + 1 - p.Y + dy)
                : new Vector2(dx + 0.5f, dy + 0.5f));
        }

        // All parts of somebody are one body, otherwise the way out of one would lead into the next
        bool contains(Vector2 p) => Collider3D.Hits(group, labyrinth, new Vector2(float.NaN), local(p), collisionClass);
        return contains(goal) && !(contains(from) && Collider3D.Distance(goal, position) >= Collider3D.Distance(from, position));
    }
}
