using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat;

// Blows, wounds and shots
public partial class BattleView
{
    sealed class Effect
    {
        public Sprite Sprite;
        public Vector3 Position; // On the battlefield
        public float Scale; // At a distance where a picture has its own size
        public int Frame;
        public int FrameCount;
        public int FramesPerStep = FramesPerEffectStep;
        public int Counter;

        // Something that flies: from Position to Target. When it arrives it disappears.
        public Vector3 Target;
        public int FlightFrames;
        public int FlightElapsed;
    }

    readonly List<Effect> _effects = [];

    Effect Spawn(SpriteId id, Vector3 position, float scale)
    {
        var texture = Assets.LoadTexture(id);
        if (texture?.Regions is not { Count: > 0 })
            return null;

        var effect = new Effect
        {
            Sprite = AttachChild(new Sprite(
                id,
                EffectLayer,
                SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest,
                SpriteFlags.LeftAligned)),
            Position = position,
            Scale = scale,
            FrameCount = texture.Regions.Count
        };

        LayoutEffect(effect);
        _effects.Add(effect);
        return effect;
    }

    /// <summary>The cut of a weapon of the party, always the same size</summary>
    void OnBlow(CombatBlowEvent e)
    {
        if (Spawn(Base.CombatGfx.DamageSwipe, Centre(e.TileIndex), 1.5f) is { } effect)
            effect.FramesPerStep = 1;
    }

    /// <summary>
    /// Hit feedback effect — RE'd from vtable_2 sub 8: monsters get the impact splash
    /// (file 0x28 #46) over the victim's chest point (feet + 3/4 of the scaled height);
    /// party members get the cast-burst (#47) at their virtual aim point. Both at scale (200 + 4·damage)%.
    /// </summary>
    void SpawnSplash(CombatHitEvent e)
    {
        bool isMonster = _mobs.ContainsKey(e.TileIndex);
        if (!isMonster && e.TileIndex / SavedGame.CombatColumns < SavedGame.CombatRowsForMobs)
            return;

        // The one it is about may have left the field already
        var position = isMonster ? Centre(e.TileIndex) : PartyPosition(e.TileIndex);
        if (Spawn(isMonster ? Base.CombatGfx.DamageSplat : Base.CombatGfx.DamageScratch, position, (200f + 4f * e.Amount) / 100f) is { } effect && !isMonster)
            effect.FramesPerStep = 1;
    }

    void SpawnExplosion(Mob mob)
        => Spawn(Base.CombatGfx.Explosion, Centre(mob), 2 * Math.Max(1f, mob.Participant.Effective.Monster.WidthPercentage / 100f));

    void OnShot(CombatShotEvent e)
    {
        var kind = CombatProjectile.Get(e.Kind);
        var (from, to) = (Centre(e.FromTile), Centre(e.ToTile));
        var picture = kind.Picture(to.Z - from.Z, Project(to).X < Project(from).X);
        if (Spawn(picture, from, CombatProjectile.Scale) is not { } effect)
            return;

        effect.Target = to;
        effect.FlightFrames = kind.StepsFor(to - from) * TicksPerStep / TicksPerFrame;
        effect.FramesPerStep = StepsPerAnimStep * TicksPerStep / TicksPerFrame;
    }

    void UpdateEffects()
    {
        for (int i = _effects.Count - 1; i >= 0; i--)
        {
            var effect = _effects[i];
            bool isNextFrame = ++effect.Counter % effect.FramesPerStep == 0;
            if (effect.FlightFrames > 0)
            {
                if (isNextFrame)
                    effect.Frame = (effect.Frame + 1) % effect.FrameCount;

                if (++effect.FlightElapsed >= effect.FlightFrames)
                {
                    effect.Sprite.Remove();
                    _effects.RemoveAt(i);
                    continue;
                }
            }
            else if (isNextFrame && ++effect.Frame >= effect.FrameCount)
            {
                effect.Sprite.Remove();
                _effects.RemoveAt(i);
                continue;
            }

            LayoutEffect(effect);
        }
    }

    void LayoutEffect(Effect effect)
    {
        effect.Sprite.Frame = effect.Frame;
        float progress = effect.FlightFrames > 0 ? effect.FlightElapsed / (float)effect.FlightFrames : 0;
        var (x, y, scale) = Project(effect.FlightFrames > 0 ? Vector3.Lerp(effect.Position, effect.Target, progress) : effect.Position);
        var size = FrameSize(Assets.LoadTexture(effect.Sprite.Id), effect.Frame, 0) * effect.Scale * scale;

        // Centred on the aim point (anchor 50,50 in the original).
        effect.Sprite.Position = new Vector3(-1 + 2 * (x - size.X / 2) / UiW, 1 - 2 * (y - size.Y / 2) / UiH, 0);
        effect.Sprite.Size = new Vector2(2 * size.X / UiW, -2 * size.Y / UiH);
    }
}
