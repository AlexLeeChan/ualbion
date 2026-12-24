using System;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat;

/// <summary>How a picture is put on what is behind it</summary>
public enum ParticleLook
{
    Solid,
    Half, // Half transparent
    Glow, // Its light is added to what is behind, black can't be seen
    Shine, // Like glow, but bright places hide what is behind
    Ice, Green, Orange, Pale, Fire, Dark // Only the shape, in a colour
}

/// <summary>
/// One of the many pictures that a spell consists of. It lives on the battlefield: x to the right, y up, z away from the
/// viewer. All movements are given per step, there are 40 steps in a second.
/// </summary>
public sealed class SpellParticle
{
    public SpriteId Picture { get; set; }
    public int Frame { get; set; }
    public int FrameCount { get; init; } = 1;
    public bool IsAnimated { get; set; } = true;
    public Vector3 Position { get; set; }
    public Vector3 Speed { get; set; }
    public Vector2 Size { get; set; } = Vector2.One; // Of the original picture
    public Vector2 Stretch { get; set; } = Vector2.One; // The proportions of a monster
    public Vector2 Anchor { get; init; } = new(0.5f, 0.5f); // The point of the picture that is at the position, from the upper left corner
    public ParticleLook Look { get; set; }
    public float Opacity { get; set; } = 1;
    public int Life { get; set; } // In steps, 0 = until somebody removes it
    public bool IsGone { get; set; }
    internal Sprite Sprite { get; set; }
    internal DrawLayer Layer { get; set; }

    Action<SpellParticle> _onStep;

    /// <summary>Something that it does with every step, in addition to everything else</summary>
    public SpellParticle Do(Action<SpellParticle> action) { _onStep += action; return this; }

    public SpellParticle Lasting(int steps) { Life = steps; return this; }
    public SpellParticle Moving(float x, float y, float z) { Speed = new Vector3(x, y, z); return this; }

    /// <summary>Gets smaller or larger, and disappears when it has reached the last size.</summary>
    public SpellParticle Resize(float perStep, float last) => Resize(perStep, perStep, last);
    public SpellParticle Resize(float width, float height, float last) => Do(x =>
    {
        x.Size += new Vector2(width, height);
        x.IsGone |= width < 0 ? x.Size.X < last || x.Size.Y < last : x.Size.X > last || x.Size.Y > last;
    });

    /// <summary>Grows up to a size, then shrinks until it is gone</summary>
    public SpellParticle Flare(Vector2 growth, Vector2 largest, Vector2 shrinkage)
    {
        bool isWide = false, isHigh = false;
        return Do(x =>
        {
            float width = x.Size.X + (isWide ? -shrinkage.X : growth.X), height = x.Size.Y + (isHigh ? -shrinkage.Y : growth.Y);
            isWide |= width >= largest.X;
            isHigh |= height >= largest.Y;
            x.IsGone |= width <= 0.02f || height <= 0.02f;
            x.Size = new Vector2(Math.Max(width, 0), Math.Max(height, 0));
        });
    }

    public SpellParticle Flare(float growth, float largest, float shrinkage) => Flare(new Vector2(growth), new Vector2(largest), new Vector2(shrinkage));

    /// <summary>Swings around the place where it would be otherwise</summary>
    /// <param name="direction">The directions, and how far</param>
    /// <param name="period">Steps</param>
    /// <param name="start">Part of the period</param>
    public SpellParticle Swing(Vector3 direction, int period, float start = 0)
    {
        var last = Vector3.Zero;
        float step = start * period;
        return Do(x =>
        {
            var next = direction * MathF.Sin(2 * MathF.PI * step++ / period);
            x.Position += next - last;
            last = next;
        });
    }

    /// <summary>In circles, seen from above or from the front</summary>
    public SpellParticle Circle(float radius, int period, float start, bool isLevel) =>
        Swing(new Vector3(radius, 0, 0), period, start).Swing(isLevel ? new Vector3(0, 0, radius) : new Vector3(0, radius, 0), period, start + 0.25f);

    /// <summary>Falls down and bounces off the ground</summary>
    /// <param name="gravity">How much faster it falls with every step</param>
    /// <param name="bounce">The part of the speed that is left when it bounces</param>
    /// <param name="friction">The part of the speed that is lost with every step</param>
    public SpellParticle Fall(float gravity, float bounce, float friction = 0) => Do(x =>
    {
        x.Speed = x.Speed * (1 - friction) - new Vector3(0, gravity, 0);
        x.Position += x.Speed; // As in the original this comes on top of the normal movement
        if (x.Position.Y > 0)
            return;

        x.Position = x.Position with { Y = 0 };
        x.Speed = x.Speed with { Y = -x.Speed.Y * bounce };
    });

    /// <summary>Plays its pictures once and disappears</summary>
    public SpellParticle Once(int steps)
    {
        IsAnimated = false;
        int step = 0;
        return Do(x =>
        {
            x.Frame = Math.Min(x.FrameCount - 1, step * x.FrameCount / steps);
            x.IsGone |= ++step >= steps;
        });
    }

    internal void Step()
    {
        if (Life > 0 && --Life == 0)
        {
            IsGone = true;
            return;
        }

        Position += Speed;
        _onStep?.Invoke(this);
    }
}
