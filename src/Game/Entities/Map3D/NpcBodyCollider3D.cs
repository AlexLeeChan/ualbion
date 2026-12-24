using System;
using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Labyrinth;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>For those who move: who is in the way?</summary>
public interface INpcBodies
{
    /// <summary>The one who is moving at the moment, he isn't in his own way</summary>
    Npc3D Mover { get; set; }
    IEnumerable<Npc3D> All { get; }
    bool Hits(ObjectGroup group, System.Numerics.Vector2 position, float posX, float posZ, int collisionClass);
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

    public bool Hits(ObjectGroup group, System.Numerics.Vector2 position, float posX, float posZ, int collisionClass) =>
        group != null && Hits(group, _labyrinth, position.X, position.Y, posX, posZ, collisionClass, ReadVar(V.User.Gameplay.OriginalFaults));

    public bool IsOccupied(int fromX, int fromY, int toX, int toY) => false;
    public bool IsTileBlocked(int tileX, int tileY, int collisionClass) => false;

    public bool HitsObjectAt(float posX, float posZ, int collisionClass)
    {
        bool original = ReadVar(V.User.Gameplay.OriginalFaults);
        foreach (var npc in _npcs.Values)
            if (npc != Mover && npc.IsPresent && npc.Group is { } group && Hits(group, _labyrinth, npc.Position.X, npc.Position.Y, posX, posZ, collisionClass, original))
                return true;

        return false;
    }

    /// <param name="group">What the person consists of</param>
    /// <param name="labyrinth">Holds the sizes</param>
    /// <param name="x">Middle of the person, in fields</param>
    /// <param name="y">Same</param>
    /// <param name="posX">The point in question</param>
    /// <param name="posZ">Same</param>
    /// <param name="collisionClass">Of whoever wants to go there</param>
    /// <param name="original">
    /// The original adds the way to the person instead of subtracting it. In the field of somebody who stands in the middle his
    /// body has half its size, and a second one hangs on the border of the field in front of him.
    /// </param>
    public static bool Hits(ObjectGroup group, LabyrinthData labyrinth, float x, float y, float posX, float posZ, int collisionClass, bool original)
    {
        float dx = posX - x;
        float dy = y - posZ; // From south to north
        if (MathF.Abs(dx) >= 1 || MathF.Abs(dy) >= 1)
            return false;

        float size = labyrinth.EffectiveWallWidth;
        var (east, north) = original
            ? (posX - MathF.Floor(posX) + dx, MathF.Floor(posZ) + 1 - posZ + dy)
            : (dx + 0.5f, dy + 0.5f);
        return Collider3D.Hits(group, labyrinth, east * size, north * size, collisionClass);
    }
}
