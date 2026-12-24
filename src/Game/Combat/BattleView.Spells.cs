using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.Combat;

// The spells. What each of them looks like stands in SpellShows, here it is put on the screen.
public partial class BattleView : ISpellStage
{
    static readonly Base.CombatGfx TintPicture = Base.CombatGfx.VGradientGrey; // Any will do, only its shape is used
    readonly List<SpellParticle> _particles = [];
    readonly List<SpellShow> _shows = [];
    readonly Dictionary<int, SpellParticle> _traps = [];
    readonly System.Random _chance = new(1); // Not the one that decides about the fight
    Sprite _tint;

    /// <summary>Get ready for the pictures of a spell. The battle tells it when somebody is reached.</summary>
    public SpellShow StartSpell(SpellId spell, int casterTile, int strength)
    {
        _shows.RemoveAll(x => !x.IsPlaying);
        var show = SpellShows.Create(spell).On(this, casterTile, strength);
        _shows.Add(show);
        return show;
    }

    /// <summary>A coloured ring in front of somebody who has defended himself against a spell</summary>
    public void ShowDeflection(int tile)
    {
        var show = new Deflection().On(this, tile, 100);
        _shows.Add(show);
        show.Hit(tile);
    }

    sealed class Deflection : SpellShow
    {
        protected override IEnumerable<int> OnHit(int tile)
        {
            float before = Stage.IsMonster(tile) ? -0.01f : 0.01f;
            var place = Stage.Centre(tile) + new Vector3(0, 0, before);
            Stage.Add(Base.CombatGfx.RainbowRing, place, 2, ParticleLook.Half).Flare(new Vector2(0.2f, 0.025f), new Vector2(3.2f, 2.1f), new Vector2(0.1f, 0.05f));
            foreach (var way in new[] { new Vector3(10, 0, 0), new Vector3(0, 10, 0), Vector3.Zero, new Vector3(0, -10, 0), new Vector3(-10, 0, 0) })
                Embers(place + way, 2, 15);
            yield return 64;
        }
    }

    // ------------------------------------------------------------------ what the spells may ask for

    Vector3 ISpellStage.Ground(int tile) => Ground(tile);
    Vector3 ISpellStage.Centre(int tile) => Centre(tile);
    public bool IsMonster(int tile) => _mobs.ContainsKey(tile);

    ParticleBox ISpellStage.Box(int tile)
    {
        if (!_mobs.TryGetValue(tile, out var mob))
        {
            var position = PartyPosition(tile);
            return new ParticleBox(position.X - 25, position.X + 25, 55, 105, position.Z);
        }

        var size = BodySize(mob);
        var feet = mob.Position;
        float middle = feet.X + mob.SwayOffset, bottom = mob.BobOffset - mob.Participant.Effective.Monster.Unk152;
        return new ParticleBox(middle - size.X / 2, middle + size.X / 2, bottom, bottom + size.Y, feet.Z);
    }

    Vector2 BodySize(Mob mob)
    {
        var monster = mob.Participant.Effective.Monster;
        var size = FrameSize(Assets.LoadTexture(mob.Participant.Effective.CombatGfx), mob.Sprite.Frame, 32);
        return new Vector2(size.X * Percent(monster.WidthPercentage), size.Y * Percent(monster.HeightPercentage));
    }

    static float Percent(int value) => value <= 0 ? 1 : value / 100f;

    bool ISpellStage.IsBody(int tile, float x, float y)
    {
        if (!_mobs.TryGetValue(tile, out var mob))
            return _chance.Next(12) > 2;

        var box = ((ISpellStage)this).Box(tile);
        float u = (x - box.Left) / Math.Max(1, box.Width), v = (box.Top - y) / Math.Max(1, box.Height);
        if (u is < 0 or >= 1 || v is < 0 or >= 1)
            return false;

        var texture = Assets.LoadTexture(mob.Participant.Effective.CombatGfx);
        return texture switch
        {
            IReadOnlyTexture<byte> t => Pixel(t.GetRegionBuffer(mob.Sprite.Frame), u, v) != 0,
            IReadOnlyTexture<uint> t => Pixel(t.GetRegionBuffer(mob.Sprite.Frame), u, v) >> 24 != 0,
            _ => true
        };
    }

    static T Pixel<T>(ReadOnlyImageBuffer<T> image, float u, float v) where T : unmanaged
        => image.Buffer[(int)(v * image.Height) * image.Stride + (int)(u * image.Width)];

    SpellParticle ISpellStage.Add(Base.CombatGfx picture, Vector3 position, float size, ParticleLook look, Vector2? anchor)
        => AddParticle(picture, position, size, look, anchor ?? new Vector2(0.5f));

    SpellParticle AddParticle(SpriteId picture, Vector3 position, float size, ParticleLook look, Vector2 anchor)
    {
        var particle = new SpellParticle
        {
            Picture = picture,
            FrameCount = Assets.LoadTexture(picture)?.Regions?.Count ?? 0,
            Position = position,
            Size = new Vector2(size),
            Look = look,
            Anchor = anchor
        };

        if (particle.FrameCount == 0)
            particle.IsGone = true;
        else
            _particles.Add(particle);
        return particle;
    }

    SpellParticle ISpellStage.Copy(int tile, ParticleLook look, float larger)
        => _mobs.TryGetValue(tile, out var mob) ? Copy(mob, look, larger) : null;

    // It stands behind the monster and is larger, or just in front of it and has the same size
    SpellParticle Copy(Mob mob, ParticleLook look, float larger)
    {
        var copy = AddParticle(mob.Participant.Effective.CombatGfx, mob.Position, 1, look, new Vector2(0.5f));
        copy.IsAnimated = false;
        var grown = new Vector2(1 + larger);
        copy.Size = grown;
        void Follow(SpellParticle x)
        {
            var monster = mob.Participant.Effective.Monster;
            var size = BodySize(mob) * mob.Shape.Size;
            x.Frame = mob.Sprite.Frame;
            x.Stretch = new Vector2(Percent(monster.WidthPercentage), Percent(monster.HeightPercentage)) * mob.Shape.Size;
            x.Position = mob.Position + new Vector3(
                mob.SwayOffset,
                mob.BobOffset - monster.Unk152 + mob.Shape.Height + size.Y / 2,
                larger > 0 || look == ParticleLook.Dark ? 0.01f : -0.01f);
        }

        Follow(copy);
        return copy.Do(Follow);
    }

    MonsterShape ISpellStage.Shape(int tile) => _mobs.TryGetValue(tile, out var mob) ? mob.Shape : new MonsterShape();
    float ISpellStage.Root(Base.CombatGfx picture, int frame) => PictureRoot.Find(Assets.LoadTexture((SpriteId)picture), frame);
    int ISpellStage.Random(int first, int last) => _chance.Next(first, last + 1);
    int ISpellStage.Detail => ReadVar(V.User.Gameplay.CombatDetail);
    void ISpellStage.Play(int sample)
        => Raise(new SoundEffectEvent(new SampleId(Config.AssetType.Sample, sample), 100, 0, 0, 0, SoundMode.GlobalOneShot));

    void ISpellStage.Tint(ParticleLook colour, float opacity)
    {
        if (opacity <= 0.01f)
        {
            _tint?.Remove();
            _tint = null;
            return;
        }

        _tint ??= AttachChild(new Sprite((SpriteId)TintPicture, TintLayer, FlatSprite | SpriteKeyFlags.ZeroOpaque, 0));
        _tint.Flags = FlagsFor(colour, opacity);
        _tint.Position = new Vector3(-1, 1, 0);
        _tint.Size = new Vector2(2, -2 * BackdropHeight / UiH);
    }

    // ------------------------------------------------------------------ every step

    void UpdateSpells(bool isNextPicture)
    {
        foreach (var show in _shows.ToList())
            show.Step();

        SyncTraps();
        foreach (var mob in _mobs.Values)
        {
            // Whoever is frozen is blue
            bool isFrozen = _battle.GetRoundsLeft(mob.Participant, CombatEffect.Frozen) > 0;
            if (isFrozen && mob.Ice == null)
            {
                mob.Ice = Copy(mob, ParticleLook.Ice, 0);
                mob.Ice.Opacity = 0.5f;
            }
            else if (!isFrozen && mob.Ice != null)
            {
                mob.Ice.IsGone = true;
                mob.Ice = null;
            }
        }

        for (int i = 0; i < _particles.Count; i++) // They can make new ones
        {
            var particle = _particles[i];
            if (particle.IsGone)
                continue;

            particle.Step();
            if (isNextPicture && particle.IsAnimated)
                particle.Frame = (particle.Frame + 1) % particle.FrameCount;
        }

        foreach (var particle in _particles)
            if (particle.IsGone)
                particle.Sprite?.Remove();
        _particles.RemoveAll(x => x.IsGone);
    }

    // A small flash of lightning marks the squares with a trap
    void SyncTraps()
    {
        for (int tile = 0; tile < SavedGame.CombatRows * SavedGame.CombatColumns; tile++)
        {
            bool isThere = _battle.HasTrap(tile);
            if (isThere && !_traps.ContainsKey(tile))
                _traps[tile] = AddParticle((SpriteId)Base.CombatGfx.WigglyBolt, Ground(tile), 1.5f, ParticleLook.Solid, new Vector2(0.5f));
            else if (!isThere && _traps.Remove(tile, out var trap))
                trap.IsGone = true;
        }
    }

    const SpriteKeyFlags FlatSprite = SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest;

    static SpriteFlags FlagsFor(ParticleLook look, float opacity)
    {
        var flags = SpriteFlags.LeftAligned | look switch
        {
            ParticleLook.Shine => SpriteFlags.Shine,
            ParticleLook.Ice => SpriteFlags.SilhouetteIce,
            ParticleLook.Green => SpriteFlags.SilhouetteGreen,
            ParticleLook.Orange => SpriteFlags.SilhouetteOrange,
            ParticleLook.Pale => SpriteFlags.SilhouettePale,
            ParticleLook.Fire => SpriteFlags.SilhouetteFire,
            ParticleLook.Dark => SpriteFlags.SilhouetteBlack,
            _ => 0
        };

        if (look == ParticleLook.Half)
            opacity /= 2;
        return opacity < 1 ? flags.SetOpacity(opacity) : flags;
    }

    /// <summary>
    /// Everything is drawn from the back to the front. The space between two rows of monsters is divided into slices, and
    /// in each of them light comes before solid things. Whatever is exactly where a monster stands is in front of it.
    /// </summary>
    static DrawLayer LayerAt(float z, ParticleLook look)
    {
        int row = SavedGame.CombatRowsForMobs;
        while (row >= 0 && Ground(row * SavedGame.CombatColumns).Z < z)
            row--;

        float distance = Ground(0).Z - Ground(SavedGame.CombatColumns).Z, last = row < 0 ? Ground(0).Z + distance : Ground(row * SavedGame.CombatColumns).Z;
        int slice = Math.Clamp((int)((last - z) * SlicesPerRow / distance), 0, SlicesPerRow - 1);
        return (DrawLayer)((int)RowLayer(row) + 1 + 2 * slice + (look == ParticleLook.Glow ? 0 : 1));
    }

    /// <summary>Those who walk or are teleported to another row are drawn between those who stand there now</summary>
    static DrawLayer LayerOf(Mob mob)
    {
        for (int row = 0; row <= SavedGame.CombatRowsForMobs; row++)
            if (Math.Abs(Ground(row * SavedGame.CombatColumns).Z - mob.Position.Z) < 0.001f)
                return RowLayer(row);
        return LayerAt(mob.Position.Z, ParticleLook.Solid);
    }

    void LayoutParticles()
    {
        foreach (var x in _particles)
        {
            var (px, py, scale) = Project(x.Position);
            var size = FrameSize(Assets.LoadTexture(x.Picture), x.Frame, 0) * x.Size * x.Stretch * scale;
            if (x.Position.Z < NearestDepth || size.X * size.Y <= 0) // Behind the viewer
            {
                x.Sprite?.Remove();
                x.Sprite = null;
                continue;
            }

            var layer = LayerAt(x.Position.Z, x.Look);
            if (x.Sprite == null)
            {
                x.Sprite = AttachChild(new Sprite(x.Picture, layer, x.Look == ParticleLook.Glow ? FlatSprite | SpriteKeyFlags.Additive : FlatSprite, FlagsFor(x.Look, x.Opacity)));
            }

            x.Sprite.Layer = layer;
            x.Sprite.Flags = FlagsFor(x.Look, x.Opacity);
            x.Sprite.Frame = x.Frame;
            x.Sprite.Position = new Vector3(-1 + 2 * (px - size.X * x.Anchor.X) / UiW, 1 - 2 * (py - size.Y * x.Anchor.Y) / UiH, 0);
            x.Sprite.Size = new Vector2(2 * size.X / UiW, -2 * size.Y / UiH);
        }
    }

    bool IsShowingSpell => _shows.Exists(x => x.IsPlaying);
}
