using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Game.Entities.Map2D;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// Faithful 3D collision primitives (RE docs/re/RE_COLLISION3D.md, address-stamped from MAIN.EXE):
///
/// - TILE passability (fcn.0001eeb8): the wall/floor/ceiling record's raw collision byte is
///   tested against ONE bit selected by the mover's collision class — `raw &amp; (0x08 &lt;&lt; class)`.
///   The party is class 0 (word[0x153ccc], only ever written 0) → bit 0x08 exactly. NoClip
///   NPCs (MapNpc flag 0x40) are class 1 → bit 0x10: they pass normal walls (0x08) but are
///   stopped by dedicated 0x10 fence records; 0x18 blocks both. The old union mask 0x78
///   wrongly blocked the party on 0x10/0xF0 records — the impassable archway/pillar-floor bug.
///   Floor idx 0 is never a block; objects are NOT part of tile passability.
///
/// - OBJECT overlap (fcn.0001f07e): each solid sub-object of the tile's object group is a
///   SQUARE of half-extent MapWidth/2 (objInfo+0xC) on both axes around its sub-position;
///   the mover is a point; no margin. A pylon blocks its ~29-unit box, not the whole tile.
/// </summary>
public class Collider3D(LogicalMap3D logicalMap) : Component, IMovementCollider
{
    readonly LogicalMap3D _logicalMap = logicalMap ?? throw new System.ArgumentNullException(nameof(logicalMap));

    protected override void Subscribed()
    {
        // New map = new collider; world-scoped active spells (Levitation) don't follow
        // the party across maps.
        Magic.ActivePartySpells.OnMapChange();
        Resolve<ICollisionManager>()?.Register(this);
    }

    protected override void Unsubscribed() => Resolve<ICollisionManager>()?.Unregister(this);

    const int PartyClass = Collision3DStep.PartyClass;
    static uint ClassBit(int collisionClass) => 0x08u << Math.Clamp(collisionClass, 0, 3);

    float TileSize => _logicalMap.Labyrinth?.EffectiveWallWidth ?? 512f;

    /// <summary>Tile-granular query for pathing / spawns (party class). Includes a
    /// remake-only object heuristic: a tile whose solid object AABB covers the tile centre
    /// is unusable as a BFS waypoint (fine movement dodges edge objects itself).</summary>
    public bool IsOccupied(int fromX, int fromY, int toX, int toY)
        => IsTileBlocked(toX, toY, PartyClass)
           || HitsObjectAt(toX + 0.5f, toY + 0.5f, PartyClass);

    public bool IsTileBlocked(int tileX, int tileY, int collisionClass)
    {
        if (tileX < 1 || tileY < 1 || tileX >= _logicalMap.Width || tileY >= _logicalMap.Height)
            return true; // Outside of the map. The first row and column are made up, see BaseMapData.OffsetX

        uint bit = ClassBit(collisionClass);

        var (_, wall) = _logicalMap.GetWall(tileX, tileY);
        if (wall != null && (wall.Collision & bit) != 0)
            return true;

        var (_, floor) = _logicalMap.GetFloor(tileX, tileY);
        if (floor != null && (floor.Unk1 & bit) != 0)
            return true;

        var (_, ceiling) = _logicalMap.GetCeiling(tileX, tileY);
        if (ceiling != null && (ceiling.Unk1 & bit) != 0)
            return true;

        return false;
    }

    public bool HitsObjectAt(float posX, float posZ, int collisionClass) => IsInTheWay(float.NaN, float.NaN, posX, posZ, collisionClass);
    public bool IsInTheWay(float fromX, float fromZ, float toX, float toZ, int collisionClass)
    {
        int tx = (int)MathF.Floor(toX);
        int tz = (int)MathF.Floor(toZ);
        if (tx < 0 || tz < 0 || tx >= _logicalMap.Width || tz >= _logicalMap.Height)
            return false;

        var group = _logicalMap.GetObject(tx, tz);
        var objects = _logicalMap.Labyrinth?.Objects;
        if (group == null || objects == null)
            return false;

        float tileSize = TileSize;
        // Only the things of the goal's own field count, so somebody who comes from another field isn't inside of any of them
        bool isSameField = MathF.Floor(fromX) == tx && MathF.Floor(fromZ) == tz;
        var from = isSameField ? new Vector2(fromX - tx, tz + 1 - fromZ) * tileSize : new Vector2(float.NaN);
        return Hits(group, _logicalMap.Labyrinth, from, new Vector2(toX - tx, tz + 1 - toZ) * tileSize, collisionClass);
    }

    /// <summary>
    /// Is a point inside one of the solid objects of a group (Check_3D_object_group_collision)?
    /// All coordinates are in cm to the east and north, from the south-west corner of the field, or of the field that a person is standing in.
    /// </summary>
    /// <param name="group">The objects</param>
    /// <param name="labyrinth">Holds their sizes</param>
    /// <param name="from">
    /// Where the mover is now. If that is in the same object, he may go on as long as he doesn't get deeper into it. NaN = he isn't anywhere yet
    /// </param>
    /// <param name="middle">Of somebody who consists of these objects. They are one body then, otherwise the way out of one part would lead into the next</param>
    /// <param name="goal">The point in question</param>
    /// <param name="collisionClass">Of the mover</param>
    public static bool Hits(ObjectGroup group, LabyrinthData labyrinth, Vector2 from, Vector2 goal, int collisionClass, Vector2? middle = null)
    {
        bool wasInside = false, isInside = false;
        uint bit = ClassBit(collisionClass);
        foreach (var sub in group.SubObjects)
        {
            if (sub == null || sub.ObjectInfoNumber >= labyrinth.Objects.Count)
                continue;

            var info = labyrinth.Objects[sub.ObjectInfoNumber];
            if (info == null || (info.Collision & bit) == 0)
                continue;

            int half = info.MapWidth / 2;
            var place = labyrinth.Place(sub);
            var centre = new Vector2(place.X, place.Z);
            bool contains(Vector2 p) => p.X >= centre.X - half && p.X < centre.X + half && p.Y >= centre.Y - half && p.Y < centre.Y + half;
            var (was, @is) = (contains(from), contains(goal));
            if (middle == null && @is && !(was && Distance(goal, centre) >= Distance(from, centre)))
                return true;

            wasInside |= was;
            isInside |= @is;
        }

        return middle is { } m && isInside && !(wasInside && Distance(goal, m) >= Distance(from, m));
    }

    static float Distance(Vector2 a, Vector2 b) => MathF.Max(MathF.Abs(a.X - b.X), MathF.Abs(a.Y - b.Y));
}
