using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Game.Entities.Map2D;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// Finds out what is under the mouse in the 3D view: a wall, a floor or ceiling, one of the objects on a field, or a person.
/// The original asks its renderer which of them has drawn the pixel, so one can look through holes and past narrow things.
/// </summary>
public class FieldPicker(LogicalMap3D map, IAssetManager assets)
{
    const int MaxFields = 40;

    /// <param name="X">Field</param>
    /// <param name="Y">Same</param>
    /// <param name="Person">Index in the list given to <see cref="Pick"/>, or -1</param>
    public readonly record struct Hit(int X, int Y, int Person);

    Vector3 Size => map.Labyrinth.TileSize;

    /// <param name="eye">Position of the camera</param>
    /// <param name="ray">Direction in which to look, of any length</param>
    /// <param name="ahead">Where the camera looks. Objects always face it</param>
    /// <param name="people">What they consist of, and the middle of their fields in units of a field</param>
    public Hit? Pick(Vector3 eye, Vector3 ray, Vector3 ahead, IReadOnlyList<(ObjectGroup Group, Vector2 Position)> people)
    {
        ArgumentNullException.ThrowIfNull(people);
        ahead = Vector3.Normalize(ahead with { Y = 0 });
        float best = float.PositiveInfinity;
        Hit? result = null;
        void add(float distance, Hit hit)
        {
            if (distance <= 0 || distance >= best) return;
            best = distance;
            result = hit;
        }

        for (int i = 0; i < people.Count; i++)
        {
            var (group, position) = people[i];
            if (group != null)
                add(PickGroup(group, new Vector2(position.X - 0.5f, position.Y - 0.5f), eye, ray, ahead), new Hit((int)MathF.Floor(position.X), (int)MathF.Floor(position.Y), i));
        }

        // From field to field along the ray
        float px = eye.X / Size.X, py = eye.Z / Size.Z, dx = ray.X / Size.X, dy = ray.Z / Size.Z;
        int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py);
        int stepX = dx < 0 ? -1 : 1, stepY = dy < 0 ? -1 : 1;
        float nextX = dx == 0 ? float.PositiveInfinity : (x + (stepX > 0 ? 1 : 0) - px) / dx;
        float nextY = dy == 0 ? float.PositiveInfinity : (y + (stepY > 0 ? 1 : 0) - py) / dy;
        float level = ray.Y < 0 ? -eye.Y / ray.Y : ray.Y > 0 ? (Size.Y - eye.Y) / ray.Y : float.PositiveInfinity;
        float entered = 0;
        bool isAlongX = false;

        for (int i = 0; i < MaxFields && x >= 1 && y >= 1 && x < map.Width && y < map.Height; i++)
        {
            var (_, wall) = map.GetWall(x, y);
            if (i > 0 && wall != null && entered < level)
            {
                var at = eye + ray * entered;
                float along = isAlongX ? at.Z / Size.Z : at.X / Size.X;
                along -= MathF.Floor(along);
                if (isAlongX ? stepX < 0 : stepY > 0) // Pictures begin on the left, wherever one stands
                    along = 1 - along;

                if (IsSolid(wall, along, 1 - at.Y / Size.Y))
                {
                    add(entered, new Hit(x, y, -1));
                    break;
                }
            }

            if (map.GetObject(x, y) is { } group)
                add(PickGroup(group, new Vector2(x, y), eye, ray, ahead), new Hit(x, y, -1));

            float left = MathF.Min(nextX, nextY);
            if (level <= left)
            {
                bool isThere = ray.Y < 0 ? map.GetFloor(x, y).Item1 != 0 : map.GetCeiling(x, y).Item1 != 0;
                if (isThere)
                    add(level, new Hit(x, y, -1));
                break;
            }

            entered = left;
            isAlongX = nextX < nextY;
            if (isAlongX) { x += stepX; nextX += stepX / dx; }
            else { y += stepY; nextY += stepY / dy; }
        }

        return result;
    }

    // Distance in multiples of the ray, 0 = not hit
    float PickGroup(ObjectGroup group, Vector2 corner, Vector3 eye, Vector3 ray, Vector3 ahead)
    {
        float best = 0;
        var right = new Vector3(-ahead.Z, 0, ahead.X);
        foreach (var sub in group.SubObjects)
        {
            if (sub == null || sub.ObjectInfoNumber >= map.Labyrinth.Objects.Count || map.Labyrinth.Objects[sub.ObjectInfoNumber] is not { } info || info.Id.IsNone)
                continue;

            var place = map.Labyrinth.Place(sub);
            var foot = new Vector3(corner.X * Size.X + place.X, place.Y, (corner.Y + 1) * Size.Z - place.Z);
            float distance, u, v;
            if ((info.Properties & LabyrinthObjectFlags.FloorObject) != 0)
            {
                if (ray.Y == 0) continue;
                distance = (foot.Y - eye.Y) / ray.Y;
                var at = eye + ray * distance - foot;
                (u, v) = (at.X / info.MapWidth + 0.5f, at.Z / info.MapHeight + 0.5f);
            }
            else
            {
                float slope = Vector3.Dot(ray, ahead);
                if (slope <= 0) continue;
                distance = Vector3.Dot(foot - eye, ahead) / slope;
                var at = eye + ray * distance - foot;
                (u, v) = (Vector3.Dot(at, right) / info.MapWidth + 0.5f, 1 - at.Y / info.MapHeight);
            }

            if (distance > 0 && (best == 0 || distance < best) && u is >= 0 and < 1 && v is >= 0 and < 1 && !IsTransparent(assets.LoadMapObject(info.Id) as ITexture, u, v))
                best = distance;
        }

        return best;
    }

    bool IsSolid(Wall wall, float u, float v)
    {
        if ((wall.Properties & (Wall.WallFlags.AlphaTested | Wall.WallFlags.Transparent)) == 0)
            return true;

        return !IsTransparent(assets.LoadTexture(wall.SpriteId), u, v);
    }

    static bool IsTransparent(ITexture texture, float u, float v)
    {
        if (texture is not { Regions.Count: > 0 })
            return false;

        var region = texture.Regions[0];
        int x = Math.Clamp((int)(u * region.Width), 0, region.Width - 1), y = Math.Clamp((int)(v * region.Height), 0, region.Height - 1);
        return texture switch
        {
            PaletteShadedTexture shaded => PaletteShadedTexture.PaletteIndex(at(shaded)) == 0,
            IReadOnlyTexture<uint> colours => at(colours) >> 24 == 0,
            IReadOnlyTexture<byte> indices => at(indices) == 0,
            _ => false
        };

        T at<T>(IReadOnlyTexture<T> t) where T : unmanaged
        {
            var buffer = t.GetRegionBuffer(0);
            return buffer.Buffer[y * buffer.Stride + x];
        }
    }
}
