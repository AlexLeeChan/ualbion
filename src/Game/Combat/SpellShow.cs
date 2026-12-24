using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Base;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat;

/// <summary>The space that somebody takes up on the battlefield, flat like his picture</summary>
public readonly record struct ParticleBox(float Left, float Right, float Bottom, float Top, float Depth)
{
    public float Width => Right - Left;
    public float Height => Top - Bottom;
    public float Middle => (Left + Right) / 2;
}

/// <summary>What the spells need to know about the battlefield, and what they can do with it</summary>
public interface ISpellStage
{
    Vector3 Ground(int tile);

    /// <summary>The place to hit somebody</summary>
    Vector3 Centre(int tile);
    ParticleBox Box(int tile);
    bool IsMonster(int tile);

    /// <summary>Whether a point belongs to the body of a monster. Of the party nothing can be seen, so it is a matter of luck.</summary>
    bool IsBody(int tile, float x, float y);

    SpellParticle Add(CombatGfx picture, Vector3 position, float size = 1, ParticleLook look = ParticleLook.Solid, Vector2? anchor = null);

    /// <summary>A second picture of a monster that moves with it, or null for the party</summary>
    SpellParticle Copy(int tile, ParticleLook look, float larger = 0);

    /// <summary>What a spell does to the picture of a monster</summary>
    MonsterShape Shape(int tile);

    /// <summary>How far to the right of the middle something comes out of the ground in a picture</summary>
    float Root(CombatGfx picture, int frame);
    void Play(int sample);

    /// <summary>Everything gets a colour, 0 = as usual</summary>
    void Tint(ParticleLook colour, float opacity);
    int Random(int first, int last);

    /// <summary>1 = only what is necessary, 3 = as usual, 5 = everything</summary>
    int Detail { get; }
}

/// <summary>What a spell does to the picture of a monster</summary>
public sealed class MonsterShape
{
    public Vector2 Size { get; set; } = Vector2.One;
    public float Height { get; set; } // Above the place where it is otherwise
    public bool IsHalf { get; set; }
    public bool IsHidden { get; set; }
}

/// <summary>
/// The pictures of one spell. A battle calls the parts in this order: Begin, then for everybody it is aimed at Approach, and
/// Hit or Fail, at last End. Every part is a list of pauses, in steps of 1/40 second.
/// </summary>
public abstract class SpellShow
{
    /// <summary>Instead of a pause: now it hurts</summary>
    protected const int Strike = -1;

    ISpellStage _stage;
    IEnumerator<int> _script;
    int _pause;

    protected ISpellStage Stage => _stage;
    protected int CasterTile { get; private set; }
    protected int Strength { get; private set; }

    /// <summary>The spell has reached somebody, the battle can go on</summary>
    public bool HasStruck { get; private set; } = true;
    public bool IsPlaying => _script != null;

    internal SpellShow On(ISpellStage stage, int casterTile, int strength)
    {
        (_stage, CasterTile, Strength) = (stage, casterTile, strength);
        return this;
    }

    public void Begin(IReadOnlyList<int> tiles) => Start(OnBegin(tiles));
    public void Approach(int tile) => Start(OnApproach(tile));
    public void Hit(int tile) => Start(OnHit(tile));
    public void Fail(int tile) => Start(OnFail(tile));
    public void End(IReadOnlyList<int> tiles) => Start(OnEnd(tiles));

    /// <summary>A trap goes off</summary>
    public void GoOff(int tile) => Start(OnGoOff(tile));

    protected virtual IEnumerable<int> OnBegin(IReadOnlyList<int> tiles) => null;
    protected virtual IEnumerable<int> OnApproach(int tile) => null;
    protected virtual IEnumerable<int> OnHit(int tile) => null;
    protected virtual IEnumerable<int> OnFail(int tile) => null;

    /// <param name="tiles">Those who were hit</param>
    protected virtual IEnumerable<int> OnEnd(IReadOnlyList<int> tiles) => null;
    protected virtual IEnumerable<int> OnGoOff(int tile) => null;

    void Start(IEnumerable<int> script)
    {
        _script = script?.GetEnumerator();
        _pause = 0;
        HasStruck = script == null;
        if (script != null)
            Advance();
    }

    internal void Step()
    {
        if (_script != null && --_pause <= 0)
            Advance();
    }

    void Advance()
    {
        while (_pause <= 0)
        {
            if (!_script.MoveNext())
            {
                _script.Dispose();
                _script = null;
                HasStruck = true;
                return;
            }

            if (_script.Current == Strike)
                HasStruck = true;
            else
                _pause = _script.Current;
        }
    }

    // ------------------------------------------------------------------ what several spells have in common

    protected static readonly Vector2 AtTheBottom = new(0.5f, 1);
    protected const float FieldWidth = 384, FieldHeight = 160, FieldDepth = 320;

    static readonly CombatGfx[] Stars = [CombatGfx.RotatingStarWhite, CombatGfx.RotatingStarYellow, CombatGfx.RotatingStarOrange];
    static readonly CombatGfx[] Sparks =
    [
        CombatGfx.ShrinkParticle1, CombatGfx.ShrinkParticle2, CombatGfx.ShrinkParticle3, CombatGfx.ShrinkParticle4,
        CombatGfx.ShrinkParticle5, CombatGfx.ShrinkParticle6, CombatGfx.ShrinkParticle7, CombatGfx.ShrinkParticle8
    ];

    protected static CombatGfx Star(int kind) => Stars[kind];
    protected static CombatGfx Spark(int kind) => Sparks[kind];
    protected static (int First, int Last) Blue => (0, 2);
    protected static (int First, int Last) Fiery => (6, 7);
    protected static (int First, int Last) Colourful => (0, 7);

    /// <summary>A value for a weak and one for a strong spell</summary>
    protected int ByStrength(int weak, int strong) => weak + (strong - weak) * Strength / 100;
    protected float Random(float first, float last) => Stage.Random((int)(first * 100), (int)(last * 100)) / 100f;
    protected Vector3 Around(Vector3 centre, float x, float y, float z) => centre + new Vector3(Random(-x, x), Random(-y, y), Random(-z, z));
    float RandomSide(float least, float most) => Stage.Random(0, 1) == 0 ? Random(-most, -least) : Random(least, most);

    /// <summary>How many steps something needs for a way, and what it moves with each of them</summary>
    protected static (int Steps, Vector3 Speed) Way(Vector3 from, Vector3 to, float perStep)
    {
        int steps = (int)((to - from).Length() / perStep);
        return steps < 1 ? (0, Vector3.Zero) : (steps, (to - from) / steps);
    }

    protected SpellParticle Fly(CombatGfx picture, Vector3 from, Vector3 to, float perStep, out int steps, ParticleLook look = ParticleLook.Solid)
    {
        (steps, var speed) = Way(from, to, perStep);
        return Stage.Add(picture, from, 1, look).Lasting(Math.Max(1, steps)).Moving(speed.X, speed.Y, speed.Z);
    }

    /// <summary>A shower of sparks that jump over the ground</summary>
    protected void Burst(Vector3 position, int amount, float speed, int life, float size, (int First, int Last) colours)
    {
        for (int i = 0; i < amount; i++)
        {
            var spark = Stage.Add(Spark(Stage.Random(colours.First, colours.Last)), position, Random(size, size * 1.5f), ParticleLook.Glow)
                .Lasting(Stage.Random(life, life * 3 / 2))
                .Moving(RandomSide(0.1f, speed), Stage.Random(0, 1) == 0 ? Random(-speed / 2, 0.05f) : Random(0.2f, speed * 2), RandomSide(0.1f, speed))
                .Fall(Random(0.1f, 0.14f), 0.6f);
            spark.Frame = Stage.Random(0, 5);
        }
    }

    protected void Embers(Vector3 position, int kind, int amount)
    {
        for (int i = 0; i < amount; i++)
        {
            Stage.Add(Spark(kind), position, Random(0.4f, 0.6f), ParticleLook.Shine)
                .Moving(Random(-2, 2), Random(-1, 3), Random(-2, 2))
                .Fall(Random(0.1f, 0.15f), 2.4f, 0.12f)
                .Once(20);
        }
    }

    protected void GroundGlow(Vector3 position, float size, int steps) =>
        Stage.Add(CombatGfx.PlasmaBolt, position with { Y = 0 }, size, ParticleLook.Shine, AtTheBottom).Once(steps);

    /// <summary>A shine around a monster</summary>
    protected List<SpellParticle> Halo(int tile, float larger, int life = 0)
    {
        var result = new List<SpellParticle>();
        for (int i = 1; i <= 3 && Stage.IsMonster(tile); i++)
            result.Add(Stage.Copy(tile, ParticleLook.Glow, larger * i / 3).Lasting(life));
        return result;
    }

    protected static void Remove(IEnumerable<SpellParticle> particles)
    {
        foreach (var particle in particles)
            particle.IsGone = true;
    }

    /// <summary>A star that is there for a moment</summary>
    protected void Twinkle(Vector3 position) => Stage.Add(Star(0), position, 0.1f).Flare(0.05f, 1, 0.15f);

    protected void TwinkleOver(int tile, int count)
    {
        var box = Stage.Box(tile);
        for (int i = 0; i < count; i++)
        {
            float x = Random(box.Left, box.Right), y = Random(box.Bottom, box.Top);
            if (Stage.IsBody(tile, x, y) && Stage.Random(0, 1) == 1)
                Twinkle(new Vector3(x, y, box.Depth - 0.05f));
        }
    }

    /// <summary>Every spell of the Dji-Kas begins with a seed of the Triifalai that the caster throws.</summary>
    protected IEnumerable<int> ThrowSeed(Vector3 to, int sparks, (int First, int Last) colours)
    {
        Stage.Play(201);
        var from = Stage.Centre(CasterTile);
        Fly(CombatGfx.TriifalaiSeed, from, to, 5, out int steps);
        for (int i = 1; i <= 3; i++)
        {
            var glow = Fly(CombatGfx.TriifalaiSeed, from + new Vector3(0, 0, 0.01f * i), to, 5, out _, ParticleLook.Glow);
            glow.Size = new Vector2(1 + ByStrength(20, 80) / 100f * i / 3);
        }

        yield return steps;
        Burst(to with { Y = Math.Max(to.Y, 5) }, sparks, Random(0.5f, 1), Stage.Random(25, 35), Random(0.3f, 0.4f), colours);
    }

    /// <summary>What there is to see when a member of the party is under the influence of friendly magic: stardust</summary>
    protected IEnumerable<int> Stardust(int tile)
    {
        if (Stage.IsMonster(tile))
            yield break;

        for (int step = 0; step < 96; step++)
        {
            var top = Stage.Centre(tile) with { Y = 100 };
            foreach (int side in new[] { -10, 0, 10 })
                DropDust(top + new Vector3(side, 0, 0), 5, 1);
            yield return 1;
        }

        yield return 32;
    }

    protected SpellParticle DropDust(Vector3 top, float spread, float size)
    {
        bool isTiny = size < 1;
        var dust = Stage.Add(isTiny ? Spark(7) : Spark(0), top + new Vector3(Random(-spread, spread), 0, Random(-spread, spread)), size, ParticleLook.Half)
            .Lasting(Stage.Random(40, 59))
            .Moving(0, -Random(1, 4), 0)
            .Do(x =>
            {
                x.IsGone |= x.Position.Y <= 0;
                if (!isTiny && Stage.Random(0, 3) == 0)
                    DropDust(x.Position, spread, 0.5f);
            });
        dust.Frame = Stage.Random(0, 5);
        return dust;
    }

    /// <summary>The sky gets light for a moment</summary>
    protected IEnumerable<int> LightenSky(float brightness)
    {
        for (int step = 1; step <= 8; step++)
        {
            Stage.Tint(ParticleLook.Ice, brightness * (4 - Math.Abs(4 - step)) / 4);
            yield return 1;
        }
    }

    protected IEnumerable<int> Explode(int tile)
    {
        float size = Stage.Box(tile).Height * 1.5f / FieldHeight;
        Stage.Add(CombatGfx.Flash, Stage.Centre(tile), size, ParticleLook.Glow).Resize(-0.16f, -0.02f, 0.02f);
        Stage.Play(235);
        yield return Strike;
        foreach (int pause in LightenSky(0.5f))
            yield return pause;
    }

    /// <summary>Nothing is left of a monster but a cloud of little pieces</summary>
    protected List<SpellParticle> Dissolve(int tile)
    {
        var result = new List<SpellParticle>();
        if (!Stage.IsMonster(tile))
            return result;

        const int columns = 18, rows = 24;
        var box = Stage.Box(tile);
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < columns; x++)
            {
                var position = new Vector3(box.Left + box.Width * (x + 0.5f) / columns, box.Bottom + box.Height * (y + 0.5f) / rows, box.Depth);
                if (!Stage.IsBody(tile, position.X, position.Y))
                    continue;

                var piece = Stage.Add(Spark(Stage.Random(2, 5)), position, Math.Max(box.Width / columns, box.Height / rows) / 5, ParticleLook.Half);
                piece.IsAnimated = false;
                result.Add(piece);
            }
        }

        Stage.Shape(tile).IsHidden = true;
        return result;
    }

    protected void Tremble(IEnumerable<SpellParticle> pieces, float distance)
    {
        foreach (var piece in pieces)
            piece.Position = Around(piece.Position, distance, distance, distance);
    }
}
