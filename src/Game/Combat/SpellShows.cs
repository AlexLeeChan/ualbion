using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Base;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat;

/// <summary>
/// What there is to see of each spell, programmed anew. The pictures come from the data of the game. What happens in which order, the sizes, speeds and
/// times are those of the original: read in a reconstruction of its program that others have published, some of them compared with the running original. See also
/// docs/re/RE_SPELLANIM.md. The places where chance decides differ of course.
/// </summary>
public static class SpellShows
{
    static readonly Dictionary<SpellId, Func<SpellShow>> Shows = new()
    {
        [Base.Spell.ThornSnare] = () => new Snare(),
        [Base.Spell.Hurry] = () => new FriendlyMagic(),
        [Base.Spell.ViewOfLife] = () => new Scan(),
        [Base.Spell.FrostSplinter] = () => new Frost(0),
        [Base.Spell.FrostCrystal] = () => new Frost(1),
        [Base.Spell.FrostAvalanche] = () => new Frost(2),
        [Base.Spell.BlindingSpark] = () => new Beams(0),
        [Base.Spell.BlindingRay] = () => new Beams(10),
        [Base.Spell.BlindingStorm] = () => new Beams(3),
        [Base.Spell.SleepSpores] = () => new Spores(),
        [Base.Spell.ThornTrap] = () => new Thorns(),
        [Base.Spell.RemoveTrapDK] = () => new Clearance(true),
        [Base.Spell.Fungification] = () => new Fungi(),
        [Base.Spell.Teleporter] = () => new Beaming(),
        [Base.Spell.QuickWithdrawal] = () => new Departure(),
        [Base.Spell.GoddessWrath] = () => new Rift(),
        [Base.Spell.Irritation] = () => new Whirl(),
        [Base.Spell.Berserk] = () => new FriendlyMagic(),
        [Base.Spell.BanishDemon] = () => new Ascension(),
        [Base.Spell.BanishDemons] = () => new Ascension(),
        [Base.Spell.DemonExodus] = () => new Ascension(),
        [Base.Spell.SmallFireball] = () => new Ball(0.75f),
        [Base.Spell.MagicShield] = () => new FriendlyMagic(),
        [Base.Spell.Boasting] = () => new Face(),
        [Base.Spell.Shock] = () => new Face(),
        [Base.Spell.Panic] = () => new Face(),
        [Base.Spell.Fireball] = () => new Ball(1),
        [Base.Spell.LightningStrike] = () => new Discharge(),
        [Base.Spell.FireRain] = () => new RunningFire(),
        [Base.Spell.Thunderbolt] = () => new WalkingBolt(),
        [Base.Spell.FireHail] = () => new Hail(),
        [Base.Spell.Thunderstorm] = () => new Storm(),
        [Base.Spell.LightningTrap] = () => new LightningTrap(),
        [Base.Spell.BigLightningTrap] = () => new LightningTrap(),
        [Base.Spell.LightningMine] = () => new Mine(),
        [Base.Spell.BigLightningMine] = () => new Mine(),
        [Base.Spell.StealLife] = () => new Theft(CombatGfx.GreenGem, ParticleLook.Green),
        [Base.Spell.StealMagic] = () => new Theft(CombatGfx.RedGem, ParticleLook.Orange),
        [Base.Spell.PersonalProtection] = () => new FriendlyMagic(),
        [Base.Spell.KamulosGaze] = () => new Gaze(),
        [Base.Spell.RemoveTrapKK] = () => new Clearance(false),
        [Base.Spell.ZombiePanic] = () => new Breeze(CombatGfx.CloudPink),
        [Base.Spell.ZombiePoisonBreeze] = () => new Breeze(CombatGfx.CloudGreen),
        [Base.Spell.ZombieIrritation] = () => new Breeze(CombatGfx.CloudRed),
        [Base.Spell.ZombiePlagueBreeze] = () => new Breeze(CombatGfx.CloudBrown)
    };

    /// <summary>For the healing spells there is nothing to see on the battlefield.</summary>
    sealed class Healing : SpellShow
    {
        protected override IEnumerable<int> OnBegin(IReadOnlyList<int> tiles)
        {
            Stage.Play(38);
            yield return 1;
        }
    }

    /// <summary>Never null</summary>
    public static SpellShow Create(SpellId id) => Shows.TryGetValue(id, out var build) ? build() : new Healing();
    public static IReadOnlyCollection<SpellId> All => Shows.Keys;

    // ------------------------------------------------------------------ Dji-Kas

    /// <summary>Roots grow out of the ground in front of the victim and behind it, and stay there.</summary>
    sealed class Snare : SpellShow
    {
        protected override IEnumerable<int> OnApproach(int tile) => ThrowSeed(Stage.Centre(tile) with { Y = 0 }, 50, Colourful);

        protected override IEnumerable<int> OnHit(int tile)
        {
            var box = Stage.Box(tile);
            float bottom = Math.Min(0, box.Bottom);
            var last = new Vector2(box.Width / 74, (box.Top - bottom) / 78);
            var roots = new List<SpellParticle>
            {
                Stage.Add(CombatGfx.Vines1, new Vector3(box.Middle, bottom, box.Depth - 0.05f), 0.02f, anchor: AtTheBottom),
                Stage.Add(CombatGfx.Vines2, new Vector3(box.Middle, bottom, box.Depth + 0.05f), 0.02f, anchor: AtTheBottom)
            };

            yield return 4;
            Stage.Play(203);
            while (roots[0].Size != last)
            {
                foreach (var root in roots)
                    root.Size = Vector2.Min(last, root.Size + new Vector2(0.02f, 0.04f));
                yield return 1;
            }

            yield return Strike;
            yield return 12;
            foreach (var root in roots) // They wait until nobody is there any more
                root.Do(x => x.IsGone |= !Stage.IsMonster(tile));
        }
    }

    sealed class FriendlyMagic : SpellShow
    {
        protected override IEnumerable<int> OnHit(int tile) => Stardust(tile);
    }

    /// <summary>A curtain of light goes over the battlefield, and everybody shines when it reaches him.</summary>
    sealed class Scan : SpellShow
    {
        protected override IEnumerable<int> OnBegin(IReadOnlyList<int> tiles)
        {
            Stage.Play(208);
            var curtain = Stage.Add(CombatGfx.VGradientGrey, new Vector3(0, 0, -50), 1, ParticleLook.Glow, AtTheBottom).Moving(0, 0, 2);
            curtain.Size = new Vector2(FieldWidth / 2, (FieldHeight + 20) / 21);
            var halos = new List<SpellParticle>();
            var waiting = tiles.ToList();
            while (curtain.Position.Z < FieldDepth)
            {
                foreach (int tile in waiting.Where(x => Math.Abs(Stage.Box(x).Depth - curtain.Position.Z) < 5).ToList())
                {
                    halos.AddRange(Halo(tile, 0.1f));
                    waiting.Remove(tile);
                }

                yield return 1;
            }

            curtain.IsGone = true;
            Remove(halos);
            yield return 4;
        }
    }

    /// <summary>Splinters of ice cover the victim and jump off in a flash.</summary>
    /// <param name="snow">0 = none, 1 = over a row, 2 = everywhere</param>
    sealed class Frost(int snow) : SpellShow
    {
        SpellParticle _cloud;

        IEnumerable<int> Seed(int tile) => ThrowSeed(snow switch
        {
            0 => Stage.Centre(tile) with { Y = 0 },
            1 => new Vector3(0, 0, Stage.Centre(tile).Z),
            _ => new Vector3(0, 0, FieldDepth / 2)
        }, 100, Blue);

        protected override IEnumerable<int> OnApproach(int tile) => snow == 0 ? Seed(tile) : null;

        protected override IEnumerable<int> OnBegin(IReadOnlyList<int> tiles)
        {
            if (snow == 0)
                yield break;

            foreach (int pause in Seed(tiles[0]))
                yield return pause;

            yield return 16;
            float z = Stage.Centre(tiles[0]).Z, flakes = 0;
            _cloud = Stage.Add(Spark(0), new Vector3(0, FieldHeight, z), 0).Do(_ =>
            {
                for (flakes += ByStrength(25, 75) / 100f; flakes >= 1; flakes--)
                {
                    float depth = snow == 1 ? z : Random(-FieldDepth / 2, FieldDepth / 2), x = Random(-FieldWidth / 2, FieldWidth / 2);
                    float goal = Math.Clamp(x + Random(-200, 200), -FieldWidth / 2, FieldWidth / 2);
                    var flake = Fly(Spark(0), new Vector3(x, FieldHeight + Random(-0.5f, 0.5f), depth + Random(-1, 1)), new Vector3(goal, 0, depth), Random(2, 2.5f), out int _, ParticleLook.Glow);
                    (flake.Size, flake.IsAnimated, flake.Frame) = (new Vector2(0.75f), false, Stage.Random(0, 5));
                }
            });
            yield return 32;
        }

        protected override IEnumerable<int> OnHit(int tile)
        {
            var box = Stage.Box(tile);
            var ice = new List<SpellParticle>();
            Stage.Play(209);
            float size = ByStrength(20, 30) / 100f;
            const int lines = 24;
            for (int line = 0; line < lines; line++)
            {
                for (int i = 0; i < 9; i++)
                {
                    float x = Random(box.Left, box.Right), y = box.Bottom + box.Height * line / lines;
                    if (Stage.IsBody(tile, x, y))
                        ice.Add(Stage.Add(CombatGfx.SplashBlue, new Vector3(x, y, box.Depth), size, ParticleLook.Half));
                }

                yield return 1;
            }

            yield return 8;
            Stage.Play(210);
            Stage.Add(CombatGfx.Flash, Stage.Centre(tile) - new Vector3(0, 0, 0.05f), 0.1f, ParticleLook.Shine).Flare(0.25f, 1, 0.05f);
            yield return 4;
            var blue = Stage.Copy(tile, ParticleLook.Ice); // Before anybody has read that he is frozen
            if (blue != null)
                blue.Opacity = 0.5f;
            foreach (var splinter in ice)
                splinter.Moving(Random(-1.5f, 1.5f), Random(1.5f, 2.5f), Random(-1.5f, 1.5f)).Fall(Random(0.1f, 0.2f), 0.15f, 0.005f).Resize(-Random(0.2f, 0.6f) / 100, 0.02f);

            yield return snow == 2 ? 32 : 64;
            yield return Strike;
            yield return 2;
            if (blue != null)
                blue.IsGone = true;
        }

        protected override IEnumerable<int> OnEnd(IReadOnlyList<int> tiles)
        {
            if (_cloud == null)
                yield break;

            yield return 4;
            _cloud.IsGone = true;
            yield return 64;
        }
    }

    /// <summary>Broad beams of light come from above.</summary>
    /// <param name="sparks">For those spells whose beams all come at once: how many sparks fly from both sides of each one</param>
    sealed class Beams(int sparks) : SpellShow
    {
        readonly bool _isForMany = sparks > 0;

        protected override IEnumerable<int> OnBegin(IReadOnlyList<int> tiles)
            => _isForMany ? ThrowSeed(new Vector3(0, 0, Stage.Centre(tiles[0]).Z), 100, Blue) : null;

        protected override IEnumerable<int> OnApproach(int tile)
            => _isForMany ? null : ThrowSeed(Stage.Centre(tile) with { Y = 0 }, 100, Blue);

        protected override IEnumerable<int> OnHit(int tile)
        {
            if (!_isForMany)
                foreach (int pause in Shine([tile]))
                    yield return pause;
        }

        protected override IEnumerable<int> OnEnd(IReadOnlyList<int> tiles) => _isForMany && tiles.Count > 0 ? Shine(tiles) : null;

        IEnumerable<int> Shine(IReadOnlyList<int> tiles)
        {
            Stage.Play(213);
            var beams = tiles.Select(tile =>
            {
                var box = Stage.Box(tile);
                var beam = Stage.Add(CombatGfx.HGradientBlue, new Vector3(box.Middle, box.Bottom, box.Depth + 0.05f), 0.02f, ParticleLook.Glow, AtTheBottom);
                return (Beam: beam, Box: box, Width: box.Width / 32);
            }).ToList();

            float widest = beams.Max(x => x.Width), light = 0;
            for (float width = 0.02f; width <= widest; width += 0.28f)
            {
                foreach (var x in beams)
                    x.Beam.Size = new Vector2(Math.Min(width, x.Width), 300);
                Stage.Tint(ParticleLook.Pale, light = Math.Min(1, light + 0.03f));
                yield return 1;
            }

            for (int step = 0; step < 75; step++)
            {
                void Sparks(float side, float depth, int amount) => Burst(new Vector3(side, 0, depth), amount, 1, 40, 0.3f, Blue);
                if (!_isForMany && step % 10 == 0 && Stage.Detail >= 3)
                {
                    Sparks(Random(beams[0].Box.Left, beams[0].Box.Right), beams[0].Box.Depth, 30);
                    Sparks(Random(beams[0].Box.Left, beams[0].Box.Right), beams[0].Box.Depth, 30);
                }

                if (_isForMany && step % 6 == 0 && Stage.Detail >= 5)
                {
                    foreach (var x in beams)
                    {
                        Sparks(x.Box.Left + Random(10, 20), x.Box.Depth, sparks);
                        Sparks(x.Box.Right - Random(10, 20), x.Box.Depth, sparks);
                    }
                }

                yield return 1;
            }

            Stage.Play(214);
            for (float width = widest; width > 0.02f; width -= 0.07f)
            {
                foreach (var x in beams)
                    x.Beam.Size = new Vector2(Math.Clamp(x.Beam.Size.X - 0.07f, 0.02f, x.Width), 300);
                Stage.Tint(ParticleLook.Pale, light = Math.Max(0, light - 0.02f));
                yield return 1;
            }

            Stage.Tint(ParticleLook.Pale, 0);
            yield return Strike;
            yield return 8;
            Remove(beams.Select(x => x.Beam));
        }
    }

    /// <summary>A star goes to and fro above the victim, and stardust falls on it.</summary>
    sealed class Spores : SpellShow
    {
        protected override IEnumerable<int> OnApproach(int tile)
        {
            var box = Stage.Box(tile);
            return ThrowSeed(new Vector3(box.Middle, box.Top, box.Depth), 100, Blue);
        }

        protected override IEnumerable<int> OnHit(int tile)
        {
            yield return 16;
            var box = Stage.Box(tile);
            void Dust(Vector3 position) => Stage.Add(Spark(0), position + new Vector3(Random(-10, 10), Random(-1, 1), Random(-10, 10)), 0.4f, ParticleLook.Glow)
                .Lasting(Stage.Random(40, 59)).Moving(0, -Random(1, 4), 0).Do(x => x.IsGone |= x.Position.Y <= 0);

            var star = Stage.Add(Star(0), new Vector3(box.Middle, box.Top, box.Depth)).Swing(new Vector3(box.Width / 2, 0, 0), 90).Do(x => Dust(x.Position));
            var halo = Halo(tile, 0.2f);
            Stage.Play(215);
            for (int step = 0; step < 120; step += 4)
            {
                float x = Random(box.Left, box.Right), y = Random(box.Bottom, box.Top);
                if (step % ByStrength(24, 16) < 4 && Stage.IsBody(tile, x, y))
                    Stage.Add(Star(0), new Vector3(x, y, box.Depth - 0.05f)).Lasting(20).Do(z => Dust(z.Position));
                yield return 4;
            }

            Remove(halo);
            star.IsGone = true;
            yield return 52;
            yield return Strike;
            yield return 24;
        }
    }

    /// <summary>A thorny branch that hits whoever comes too close</summary>
    sealed class Thorns : SpellShow
    {
        protected override IEnumerable<int> OnHit(int tile)
        {
            foreach (int pause in ThrowSeed(Stage.Ground(tile) with { Y = 5 }, 100, Colourful))
                yield return pause;

            Stage.Play(216);
            yield return Strike;
            yield return 50;
        }

        protected override IEnumerable<int> OnGoOff(int tile)
        {
            const int stepsPerPicture = 4, blow = 18, widest = 80, highest = 74;
            const CombatGfx branchPicture = CombatGfx.ThornSwipe;
            var box = Stage.Box(tile);
            var size = new Vector2(box.Width / widest, box.Height / highest) * 0.8f;
            var ground = Stage.IsMonster(tile) ? Stage.Ground(tile) : new Vector3(box.Middle, box.Bottom, box.Depth);
            Stage.Play(218);
            var branches = Enumerable.Range(0, 4)
                .Select(i => Stage.Add(branchPicture, ground + new Vector3(0, 0, i * 0.01f - 0.05f), 1, i == 0 ? ParticleLook.Solid : ParticleLook.Glow, AtTheBottom))
                .ToList();

            // It bends to and fro, but its root stays where it is
            var roots = Enumerable.Range(0, branches[0].FrameCount).Select(x => Stage.Root(branchPicture, x)).ToList();
            for (int picture = 0; picture < roots.Count; picture++)
            {
                for (int i = 0; i < branches.Count; i++) // Three shadows of light follow the first one
                {
                    var branch = branches[i];
                    (branch.IsAnimated, branch.Size, branch.Frame) = (false, size, Math.Max(0, picture - i));
                    branch.Position = ground + new Vector3(-roots[branch.Frame] * size.X, 0, i * 0.01f - 0.05f);
                }

                yield return stepsPerPicture;
                if (picture != blow)
                    continue;

                yield return Strike;
                Stage.Play(219);
            }

            yield return 10;
            Remove(branches);
            yield return 16;
        }
    }

    sealed class Clearance(bool isLoud) : SpellShow
    {
        protected override IEnumerable<int> OnHit(int tile)
        {
            if (isLoud)
                Stage.Play(221);

            var ground = Stage.Ground(tile);
            int stars = ByStrength(8, 2), sparks = ByStrength(6, 2);
            for (int step = 0; step < 96; step++)
            {
                if (step % stars == 0)
                    Twinkle(Around(ground, 16, 0, 16));
                if (step % sparks == 0)
                    Stage.Add(Spark(Stage.Random(0, 2)), Around(ground with { Y = 5 }, 16, 0, 16), 1, ParticleLook.Half).Moving(0, Random(0.25f, 0.75f), 0).Resize(-Random(1, 2) / 100, 0.05f);
                yield return 1;
            }

            if (isLoud)
                Stage.Play(206);
            yield return Strike;
            yield return 48;
        }
    }

    sealed class Fungi : SpellShow
    {
        protected override IEnumerable<int> OnApproach(int tile) => ThrowSeed(Stage.Centre(tile) with { Y = 0 }, 100, Fiery);

        protected override IEnumerable<int> OnHit(int tile)
        {
            if (!Stage.IsMonster(tile))
                yield break;

            var box = Stage.Box(tile);
            float size = Math.Clamp(box.Width * box.Height / 35000, 0.15f, 1.5f);
            var fungi = new List<SpellParticle>();
            for (float y = box.Bottom; y < box.Top && fungi.Count < 200; y += size * 2.5f)
            {
                for (int i = 0; i < 4; i++)
                {
                    float x = Random(box.Left, box.Right);
                    if (!Stage.IsBody(tile, x, y))
                        continue;

                    int kind = Stage.Random(0, 3);
                    float swelling = Random(2, 3) / 100;
                    var position = new Vector3(x, y, box.Depth);
                    var fungus = Stage.Add(CombatGfx.Rock1 + (byte)kind, position, size);
                    var ring = Stage.Add(kind % 2 == 0 ? CombatGfx.BlueRing1 : CombatGfx.BlueRing2, position, size, ParticleLook.Half);
                    fungus.Do(f =>
                    {
                        if (f.Size.X > size + 0.1f || f.Size.X < size - 0.1f)
                            swelling = f.Size.X > size ? -Math.Abs(swelling) : Math.Abs(swelling);
                        f.Size += new Vector2(swelling);
                    });
                    ring.Do(r => (r.Position, r.Size, r.IsGone) = (fungus.Position, fungus.Size, fungus.IsGone));
                    fungi.Add(fungus);
                }

                yield return 1;
            }

            Stage.Play(223);
            yield return 24;
            yield return Strike;
            yield return 1; // Is he still there?
            bool isAlive = Stage.IsMonster(tile);
            foreach (var fungus in fungi)
            {
                if (isAlive)
                    fungus.Lasting(Stage.Random(5, 50)).Moving(Random(-1.5f, 1.5f), Random(1.5f, 2.5f), Random(-1.5f, 1.5f));
                else
                    fungus.Lasting(Stage.Random(5, 80)).Moving(Random(-0.3f, 0.3f), 0, Random(-0.3f, 0.3f));
                fungus.Fall(Random(0.15f, 0.2f), 0.55f, 0.005f);
            }

            yield return 64;
            Remove(fungi);
            Stage.Play(225);
            yield return 48;
        }
    }

    // ------------------------------------------------------------------ Dji-Kantos

    /// <summary>The victim is squeezed together until it is gone, and unfolds at another place.</summary>
    sealed class Beaming : SpellShow
    {
        const float SqueezePerStep = 0.04f, Thin = 0.02f;

        protected override IEnumerable<int> OnApproach(int tile)
        {
            if (!Stage.IsMonster(tile))
                yield break;

            Stage.Play(215);
            for (int step = 0; step < 20; step++)
            {
                TwinkleOver(tile, ByStrength(2, 4));
                yield return 1;
            }
        }

        protected override IEnumerable<int> OnHit(int tile)
        {
            if (!Stage.IsMonster(tile))
                yield break;

            Stage.Play(226);
            var shape = Stage.Shape(tile);
            var light = new List<SpellParticle>();
            shape.IsHalf = true;
            for (int step = 0; step < 40; step++)
            {
                TwinkleOver(tile, ByStrength(2, 4));
                if (step % 5 == 4)
                    light.Add(Stage.Copy(tile, ParticleLook.Glow));
                yield return 1;
            }

            var centre = Stage.Centre(tile);
            for (; shape.Size.X > Thin; shape.Size = shape.Size with { X = Math.Max(Thin, shape.Size.X - SqueezePerStep) })
                yield return 1;
            for (; shape.Size.Y > Thin; shape.Size = shape.Size with { Y = Math.Max(Thin, shape.Size.Y - SqueezePerStep) })
                yield return 1;

            Stage.Add(Star(1), centre, 0.2f, ParticleLook.Glow).Flare(0.1f, 1.5f, 0.2f);
            yield return 32;
            yield return Strike;
            yield return 1;
            Stage.Play(210);
            for (; shape.Size.Y < 1; shape.Size = shape.Size with { Y = Math.Min(1, shape.Size.Y + SqueezePerStep) })
                yield return 1;
            for (; shape.Size.X < 1; shape.Size = shape.Size with { X = Math.Min(1, shape.Size.X + SqueezePerStep) })
                yield return 1;

            yield return 20;
            foreach (var copy in light)
            {
                copy.IsGone = true;
                yield return 5;
            }

            shape.IsHalf = false;
            yield return 24;
        }
    }

    sealed class Departure : SpellShow
    {
        protected override IEnumerable<int> OnHit(int tile)
        {
            for (int step = 0; step < 80; step++)
            {
                for (int i = 0; i < 4; i++)
                    Twinkle(new Vector3(Random(-FieldWidth / 2, FieldWidth / 2), Random(0, FieldHeight), Random(-FieldDepth / 2, FieldDepth / 2)));
                yield return 1;
            }
        }
    }

    /// <summary>A rift opens in the world. The monsters fall apart, and the pieces are pulled into it.</summary>
    sealed class Rift : SpellShow
    {
        static Vector3 Place => new(0, FieldHeight / 2, FieldDepth);
        SpellParticle _rift;

        protected override IEnumerable<int> OnBegin(IReadOnlyList<int> tiles)
        {
            Stage.Play(266);
            _rift = Stage.Add(CombatGfx.TheVoid, Place, 4);
            for (float width = 0.01f; width < 5; width += 0.06f)
            {
                _rift.Size = _rift.Size with { X = width };
                yield return 1;
            }

            _rift.Swing(new Vector3(0, 1, 0), 60);
        }

        protected override IEnumerable<int> OnHit(int tile)
        {
            var halo = Halo(tile, 0.1f);
            yield return 12;
            Stage.Play(267);
            var pieces = Dissolve(tile);
            Remove(halo);
            for (int step = 0; step < 20; step++)
            {
                Tremble(pieces, 0.25f);
                yield return 1;
            }

            int longest = 0, count = 0;
            foreach (var piece in pieces.OrderBy(_ => Stage.Random(0, 10000)).ToList())
            {
                var (steps, speed) = Way(piece.Position, Around(Place, 25, 100, 0), 5);
                piece.Lasting(Math.Max(1, steps)).Moving(speed.X, speed.Y, speed.Z);
                longest = Math.Max(longest, steps);
                if (++count % 4 == 0)
                    yield return 1;
            }

            yield return longest;
        }

        protected override IEnumerable<int> OnEnd(IReadOnlyList<int> tiles)
        {
            for (float width = 5; width > 0.01f; width -= 0.06f)
            {
                _rift.Size = _rift.Size with { X = width };
                yield return 1;
            }

            _rift.IsGone = true;
        }
    }

    sealed class Whirl : SpellShow
    {
        protected override IEnumerable<int> OnHit(int tile)
        {
            var box = Stage.Box(tile);
            Stage.Play(215);
            int longest = 0;
            for (int i = 0; i < 48; i++)
            {
                float rise = Random(1.5f, 3), radius = Random(box.Width / 8, box.Width / 3), start = Random(0, 1);
                int life = (int)(box.Height / rise), kind = Stage.Random(0, 7);
                longest = Math.Max(longest, life);
                float y = Random(box.Bottom, box.Bottom + 5);
                for (int tail = 0; tail < 3; tail++)
                {
                    var spark = Stage.Add(Spark(kind), new Vector3(box.Middle, y - tail * rise, box.Depth), 1 - 0.2f * tail, tail == 0 ? ParticleLook.Shine : ParticleLook.Half)
                        .Lasting(life).Moving(0, rise, 0).Circle(radius, 45, start - tail / 45f, true);
                    spark.IsAnimated = false;
                }
            }

            yield return longest + 16;
        }
    }

    // ------------------------------------------------------------------ druids

    /// <summary>A beam comes down, and the demon goes up in it.</summary>
    sealed class Ascension : SpellShow
    {
        SpellParticle _beam;

        protected override IEnumerable<int> OnApproach(int tile)
        {
            var box = Stage.Box(tile);
            _beam = Stage.Add(CombatGfx.HGradientBlue, new Vector3(box.Middle, FieldHeight + 100, box.Depth + 0.05f), 1, ParticleLook.Glow, AtTheBottom);
            _beam.Size = new Vector2(box.Width / 32, 500);
            for (float y = _beam.Position.Y; y > box.Bottom; y -= 10)
            {
                _beam.Position = _beam.Position with { Y = y };
                yield return 1;
            }

            _beam.Position = _beam.Position with { Y = box.Bottom };
        }

        protected override IEnumerable<int> OnFail(int tile)
        {
            _beam.IsGone = true;
            yield return 1;
        }

        protected override IEnumerable<int> OnHit(int tile)
        {
            var box = Stage.Box(tile);
            var shape = Stage.Shape(tile);
            shape.IsHalf = true;
            for (float x = box.Left; x < box.Right; x += Random(0.8f, 1.6f))
            {
                Stage.Add(Spark(1), new Vector3(x, box.Bottom, box.Depth - 0.05f), Random(0.4f, 0.6f), ParticleLook.Shine)
                    .Moving(Random(-3, 3), Random(0, 2), Random(-3, 3))
                    .Do(p => (p.Speed, p.IsGone) = (p.Speed - new Vector3(0, 0.05f, 0), p.IsGone || p.Position.Y < box.Bottom))
                    .Once(Stage.Random(20, 40));
            }

            yield return 16;
            for (float height = 0; height < FieldHeight + 100 - box.Bottom; height += 2.5f)
            {
                shape.Height = height;
                shape.Size = Vector2.Max(shape.Size - new Vector2(0.03f, 0), new Vector2(0.1f, 0));
                _beam.Position = _beam.Position with { Y = box.Bottom + height };
                _beam.Size = _beam.Size with { X = Math.Max(0.1f, _beam.Size.X - 0.03f) };
                for (int i = 0; i < 3 && height < FieldHeight - 50; i++)
                    Stage.Add(Star(0), new Vector3(Random(box.Left, box.Right), box.Bottom, box.Depth + Random(-1, 1)), Random(0.2f, 0.6f), ParticleLook.Glow, AtTheBottom)
                        .Moving(0, Random(3, 4), 0).Resize(-Random(1, 1.5f) / 100, 0.02f);
                yield return 1;
            }

            shape.IsHidden = true;
            _beam.IsGone = true;
        }
    }

    /// <summary>A ball of fire</summary>
    sealed class Ball(float size) : SpellShow
    {
        SpellParticle _ball;

        protected override IEnumerable<int> OnApproach(int tile)
        {
            var from = Stage.Centre(CasterTile);
            Stage.Play(233);
            _ball = Stage.Add(CombatGfx.Fireball, from, size - 0.6f, ParticleLook.Glow);
            var ring = Stage.Add(CombatGfx.FireRing2, from, size + 3, ParticleLook.Glow);
            for (int step = 0; step < 30; step++)
            {
                _ball.Size = new Vector2(Math.Min(size, _ball.Size.X + 0.02f));
                ring.Size = new Vector2(Math.Max(size, ring.Size.X - 0.1f));
                yield return 1;
            }

            ring.IsGone = true;
            Stage.Play(234);
            (int steps, _ball.Speed) = Way(from, Stage.Centre(tile), 5);
            yield return steps;
            _ball.Speed = Vector3.Zero;
        }

        protected override IEnumerable<int> OnFail(int tile)
        {
            _ball.IsGone = true;
            yield return 1;
        }

        protected override IEnumerable<int> OnHit(int tile)
        {
            Stage.Play(235);
            Burst(_ball.Position, 75, 1, 100, 0.4f, Fiery);
            _ball.IsGone = true;
            yield return Strike;
            yield return 32;
        }
    }

    /// <summary>A terrible face above the head of the victim</summary>
    sealed class Face : SpellShow
    {
        protected override IEnumerable<int> OnHit(int tile)
        {
            var box = Stage.Box(tile);
            bool isMonster = Stage.IsMonster(tile);
            Stage.Play(230);
            var shadows = new List<SpellParticle>();
            for (int i = 1; i <= 3 && isMonster; i++)
            {
                var shadow = Stage.Copy(tile, ParticleLook.Dark);
                float largest = i * 0.05f, larger = 0;
                shadow.Opacity = 1 - i * 0.25f;
                shadow.Do(x => x.Size += new Vector2(0.01f) * (larger < largest && (larger += 0.01f) > 0 ? 1 : 0));
                shadows.Add(shadow);
            }

            float size = box.Width * 0.8f / 35;
            var face = Stage.Add(CombatGfx.FearIcon, new Vector3(box.Middle, box.Top, box.Depth - 0.02f), size * 2 / 3, ParticleLook.Glow);
            for (int step = 0; step < 60; step++)
            {
                float swing = MathF.Sin(step * MathF.PI / 16) * size / 8;
                face.Size = new Vector2(size * 5 / 8 + swing, size * 5 / 8 - swing);
                yield return 1;
            }

            // It opens its mouth, swallows the victim and disappears in it. For the party it comes closer and closer.
            Stage.Play(231);
            float top = face.Position.Y + 17 * face.Size.Y, middle = (box.Bottom + box.Top) / 2;
            for (; top - 34 * face.Size.Y > middle; face.Size += new Vector2(0, 0.08f))
            {
                face.Position = face.Position with { Y = top - 17 * face.Size.Y };
                yield return 1;
            }

            float bottom = top - 34 * face.Size.Y;
            for (; face.Size.Y > face.Size.X; face.Size -= new Vector2(0, 0.08f))
            {
                face.Position = face.Position with { Y = bottom + 17 * face.Size.Y };
                yield return 1;
            }

            while (isMonster ? face.Size.Y > 0.15f : face.Size.Y < 3)
            {
                face.Size += new Vector2(isMonster ? -0.08f : 0.08f);
                yield return 1;
            }

            face.IsGone = true;
            yield return 8;
            Remove(shadows);
        }
    }

    // ------------------------------------------------------------------ Oqulo Kamulos

    /// <summary>Balls of energy circle around the victim and rush into it.</summary>
    sealed class Discharge : SpellShow
    {
        protected override IEnumerable<int> OnHit(int tile)
        {
            const float size = 0.75f, radius = 50;
            var box = Stage.Box(tile);
            var goal = Stage.Centre(tile);
            var centre = goal + new Vector3(0, box.Height / 3, 0);
            int count = ByStrength(3, 5);
            var balls = new List<SpellParticle>();
            for (int i = 0; i < count; i++)
                for (int tail = 0; tail < 4; tail++)
                    balls.Add(Stage.Add(CombatGfx.ElectricStone, centre, size * (1 - tail / 4f), tail == 0 ? ParticleLook.Solid : ParticleLook.Glow).Circle(radius, 90, i / (float)count - tail * 0.025f, false));

            yield return 29;
            Stage.Play(234);
            var places = balls.Select(x => x.Position).ToList();
            foreach (var ball in balls)
                ball.IsGone = true;
            balls = places.Select((x, i) => Stage.Add(CombatGfx.ElectricStone, x, size * (1 - i % 4 / 4f), i % 4 == 0 ? ParticleLook.Solid : ParticleLook.Glow)).ToList();
            const int steps = 32;
            for (int step = 0; step < steps; step++)
            {
                float way = step * step / (float)(steps * steps); // Faster and faster
                for (int i = 0; i < balls.Count; i++)
                {
                    balls[i].Position = Vector3.Lerp(places[i], goal, way);
                    balls[i].Size = new Vector2(Math.Max(0.1f, balls[i].Size.X - 0.01f));
                }

                yield return 1;
            }

            Remove(balls);
            foreach (var place in new[] { goal, new Vector3(box.Left + 5, goal.Y, goal.Z), new Vector3(box.Right - 5, goal.Y, goal.Z), goal with { Y = box.Top - 5 }, goal with { Y = box.Bottom + 5 } })
                Embers(Around(place, 5, 5, 0), 1, 20);
            Halo(tile, 0.2f, 5);
            Stage.Play(235);
            yield return Strike;

            // Some light runs away over the ground
            int lights = ByStrength(3, 8);
            var runners = Enumerable.Range(0, lights).Select(_ => Stage.Add(Spark(2), Around(centre, 15, 10, 0), 1.5f)).ToList();
            for (int step = 0; step < 20; step++)
            {
                foreach (var runner in runners)
                    runner.Position = runner.Position with { Y = runner.Position.Y * (1 - 1f / (20 - step)) };
                yield return 1;
            }

            foreach (var runner in runners)
            {
                float angle = Random(0, 2 * MathF.PI);
                runner.Moving(3 * MathF.Sin(angle), 0, 3 * MathF.Cos(angle)).Do(x => x.Size = new Vector2(Math.Max(0.25f, x.Size.X - 0.01f)));
            }

            for (int step = 0; step < 32; step += 4)
            {
                foreach (var runner in runners)
                    GroundGlow(runner.Position, 1, 40);
                yield return 4;
            }

            yield return 12;
            Remove(runners);
        }
    }

    /// <summary>Fire runs from one to the next, and it rains sparks.</summary>
    sealed class RunningFire : SpellShow
    {
        Vector3 _place;
        int _steps;

        protected override IEnumerable<int> OnBegin(IReadOnlyList<int> tiles)
        {
            Stage.Play(260);
            _place = Stage.Centre(CasterTile);
            yield return 1;
        }

        protected override IEnumerable<int> OnApproach(int tile)
        {
            float size = ByStrength(40, 100) / 100f;
            var goal = Stage.Centre(tile);
            var (steps, speed) = Way(_place, goal, 12);
            for (int step = 0; step < steps; step++, _steps++)
            {
                _place += speed;
                Stage.Add(CombatGfx.Flames, _place - new Vector3(0, 0, 5), size, ParticleLook.Shine, new Vector2(0.5f, 0.85f)).Resize(-size / 100, size / 4);
                if (_steps % ByStrength(10, 4) == 0)
                    Rain(goal.Z, ByStrength(6, 12));
                yield return 1;
            }

            _place = goal;
        }

        void Rain(float z, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float x = -FieldWidth + 2 * FieldWidth * i / count + Random(-30, 30), drift = 0, fall = 0;
                int afterwards = 0;
                var spark = Stage.Add(Spark(6), new Vector3(x, FieldHeight + 30 + Random(-15, 30), z), 0.9f, ParticleLook.Glow);
                spark.IsAnimated = false;
                spark.Do(p =>
                {
                    if (afterwards > 0)
                    {
                        p.Size = new Vector2(Math.Max(0.05f, p.Size.X - 0.02f));
                        p.IsGone |= ++afterwards > 20;
                        return;
                    }

                    drift = Math.Clamp(drift + Random(-0.15f, 0.4f), -0.4f, 2);
                    fall = Math.Max(-1.5f, fall - Random(0, 1));
                    p.Position += new Vector3(drift, fall, 0);
                    if (p.Position.Y < 0)
                        afterwards = 1;
                });
            }
        }

        protected override IEnumerable<int> OnHit(int tile)
        {
            yield return Strike;
        }

        protected override IEnumerable<int> OnEnd(IReadOnlyList<int> tiles)
        {
            yield return 64;
        }
    }

    /// <summary>A flash of lightning walks along the row.</summary>
    sealed class WalkingBolt : SpellShow
    {
        List<SpellParticle> _bolt;
        Vector3 _place;

        protected override IEnumerable<int> OnBegin(IReadOnlyList<int> tiles)
        {
            float size = ByStrength(80, 260) / 100f;
            _place = Stage.Centre(tiles[0]) with { X = -FieldWidth / 2 };
            Stage.Play(239);
            _bolt = [];
            for (int i = 3; i >= 1; i--)
                _bolt.Add(Stage.Add(CombatGfx.ElectricStone, _place, 1.2f * size + 0.4f * i, ParticleLook.Glow));
            _bolt.Add(Stage.Add(CombatGfx.ElectricStone, _place, 1.2f * size));
            var bolt = Stage.Add(CombatGfx.Lightning, _place, 1, ParticleLook.Shine, AtTheBottom);
            bolt.Size = new Vector2(size, 1.75f);
            _bolt.Add(bolt);
            PutBolt(_place);
            yield return 1;
        }

        void PutBolt(Vector3 position)
        {
            foreach (var part in _bolt)
                part.Position = position with { Y = FieldHeight };
            _bolt[^1].Position = position with { Y = 0 };
        }

        protected override IEnumerable<int> OnApproach(int tile)
        {
            var goal = Stage.Centre(tile);
            var (steps, speed) = Way(_place, goal, 3);
            float jitter = 0, move = 0;
            for (int step = 0; step < steps; step++)
            {
                _place += speed;
                jitter += move;
                move = Math.Clamp(move + Random(-7.5f, 7.5f), -5, 5);
                if (Math.Abs(jitter) > 10)
                    move = -Math.Sign(jitter) * Random(5, 10);
                var position = _place + new Vector3(0, 0, jitter);
                PutBolt(position);
                GroundGlow(position, 1, 40);
                Embers(position with { Y = 5 }, 6, 4);
                yield return 1;
            }

            _place = goal;
        }

        protected override IEnumerable<int> OnHit(int tile) => Explode(tile);

        protected override IEnumerable<int> OnEnd(IReadOnlyList<int> tiles)
        {
            yield return 12;
            Remove(_bolt);
        }
    }

    /// <summary>Balls of fire fall from the sky and jump around between the flames.</summary>
    sealed class Hail : SpellShow
    {
        readonly List<SpellParticle> _fire = [];

        protected override IEnumerable<int> OnBegin(IReadOnlyList<int> tiles)
        {
            Stage.Play(261);
            float centre = Stage.IsMonster(tiles[0]) ? 0 : -FieldDepth / 2;
            Vector3 Somewhere(float y) => new(Random(-FieldWidth / 2, FieldWidth / 2), y, centre + Random(-FieldDepth / 2, FieldDepth / 2));
            var places = Enumerable.Range(0, ByStrength(8, 16)).Select(_ => Somewhere(FieldHeight)).ToList();
            foreach (var place in places)
                Stage.Add(CombatGfx.Explosion, place, 0.75f, ParticleLook.Glow).Once(75).Lasting(20);

            for (int step = 0; step < 100; step++)
            {
                Stage.Tint(ParticleLook.Fire, 0.3f + 0.1f * MathF.Sin(step * MathF.PI / 20));
                if (step == 10)
                {
                    for (int i = ByStrength(6, 12); i > 0; i--)
                    {
                        var speed = Vector3.Zero;
                        var flame = Stage.Add(CombatGfx.Flames, Somewhere(0), 1, ParticleLook.Glow, new Vector2(0.5f, 0.85f)).Do(x =>
                        {
                            speed = Vector3.Clamp(speed + new Vector3(Random(-2.5f, 2.5f), 0, Random(-2.5f, 2.5f)), new Vector3(-5, 0, -5), new Vector3(5, 0, 5));
                            x.Position = Vector3.Clamp(x.Position + speed, new Vector3(-FieldWidth / 2, 0, -FieldDepth / 2), new Vector3(FieldWidth / 2, 0, FieldDepth / 2));
                        });
                        flame.Size = new Vector2(1.5f, 0.5f);
                        _fire.Add(flame);
                    }
                }

                if (step == 20)
                {
                    foreach (var place in places)
                    {
                        _fire.Add(Stage.Add(CombatGfx.Fireball, place, 0.75f, ParticleLook.Glow, AtTheBottom)
                            .Moving(Random(-1.5f, 1.5f), -Random(2, 2.5f), Random(-1.5f, 1.5f))
                            .Do(x =>
                            {
                                if (x.Position.Y > 0 || x.Speed.Y >= 0)
                                    return;

                                Embers(x.Position, 6, 2);
                                GroundGlow(x.Position, 1.5f, 20);
                                x.Size -= new Vector2(0.04f);
                                x.IsGone |= x.Size.X < 0.15f;
                            })
                            .Fall(Random(0.15f, 0.2f), 0.55f, 0.0035f));
                    }
                }

                yield return 1;
            }
        }

        protected override IEnumerable<int> OnHit(int tile)
        {
            Stage.Play(235);
            yield return Strike;
        }

        protected override IEnumerable<int> OnEnd(IReadOnlyList<int> tiles)
        {
            yield return 12;
            Stage.Tint(ParticleLook.Fire, 0);
            Stage.Play(241);
            Remove(_fire);
        }
    }

    /// <summary>Several flashes of lightning dance over the battlefield in larger and larger circles.</summary>
    sealed class Storm : SpellShow
    {
        readonly List<List<SpellParticle>> _bolts = [];

        protected override IEnumerable<int> OnBegin(IReadOnlyList<int> tiles)
        {
            Stage.Play(239);
            int count = ByStrength(2, 6);
            float size = ByStrength(50, 100) / 100f, z = Stage.IsMonster(tiles[0]) ? 0 : -110;
            for (int i = 0; i < count; i++)
            {
                float growth = Random(0.15f, 0.75f), radius = Random(25, 75), angle = 2 * MathF.PI * i / count;
                var balls = new List<SpellParticle>(); // With a halo in the highest level
                if (Stage.Detail >= 5)
                    foreach (float larger in new[] { 1.2f, 0.8f })
                        balls.Add(Stage.Add(CombatGfx.ElectricStone, Vector3.Zero, 1.2f * size + larger, ParticleLook.Glow));
                if (Stage.Detail >= 2)
                    balls.Add(Stage.Add(CombatGfx.ElectricStone, Vector3.Zero, 1.2f * size));
                var bolt = Stage.Add(CombatGfx.Lightning, Vector3.Zero, 1, ParticleLook.Glow, AtTheBottom);
                bolt.Size = new Vector2(size, 1.75f);
                bolt.Do(x =>
                {
                    radius += growth;
                    angle += 2 * MathF.PI / 90;
                    x.Position = new Vector3(radius * MathF.Sin(angle), 0, z + radius * MathF.Cos(angle));
                    x.IsGone |= radius > FieldWidth / 2;
                    foreach (var ball in balls)
                    {
                        ball.Position = x.Position with { Y = FieldHeight };
                        ball.IsGone |= x.IsGone;
                    }

                    if (Stage.Detail >= 3) GroundGlow(x.Position, 1, 20);
                    if (Stage.Detail >= 4) Embers(x.Position with { Y = 5 }, 6, 1);
                });
                _bolts.Add([bolt, .. balls]);
            }

            yield return 40;
        }

        protected override IEnumerable<int> OnHit(int tile) => Explode(tile);

        protected override IEnumerable<int> OnEnd(IReadOnlyList<int> tiles)
        {
            foreach (var bolt in _bolts)
            {
                int life = Stage.Random(5, 40);
                foreach (var part in bolt)
                    part.Lasting(life);
            }

            yield return 47;
        }
    }

    /// <summary>Stars dance over a square, and then something lies there.</summary>
    abstract class TrapShow(int sound) : SpellShow
    {
        protected override IEnumerable<int> OnHit(int tile)
        {
            Stage.Play(242);
            if (sound != 0)
                Stage.Play(sound);

            var centre = Stage.Ground(tile) with { Y = 25 };
            int count = ByStrength(2, 6);
            for (int i = 0; i < count; i++)
                Stage.Add(Star(0), centre).Circle(30, 90, i / (float)count, true).Do(x => Embers(x.Position with { Y = 5 }, 6, 1)).Lasting(50);

            yield return 24;
            yield return Strike;
            yield return 50;
        }
    }

    sealed class LightningTrap() : TrapShow(243)
    {
        protected override IEnumerable<int> OnGoOff(int tile)
        {
            var box = Stage.Box(tile);
            var place = Stage.Centre(tile) with { Y = Math.Max(5, box.Bottom) };
            var ball = Stage.Add(CombatGfx.ElectricStone, place, 0.5f, ParticleLook.Glow);
            for (; ball.Size.X < 2; ball.Size += new Vector2(0.05f))
                yield return 1;

            Stage.Play(265);
            var flash = Stage.Add(CombatGfx.Flash, place, 0.5f, ParticleLook.Glow);
            for (; flash.Size.X < 1; flash.Size += new Vector2(0.15f))
                yield return 1;

            for (int i = ByStrength(16, 96); i > 0; i--)
            {
                float side = Random(-2, 2), depth = Random(-2, 2);
                var spark = Stage.Add(Spark(Stage.Random(0, 2)), place, 1, ParticleLook.Glow).Lasting(Stage.Random(100, 200)).Moving(side, Random(3, 6), depth).Fall(Random(0.15f, 0.2f), 0.55f, 0.0035f);
                spark.Frame = Stage.Random(0, 5);
            }

            yield return Strike;
            ball.Resize(-0.2f, 0.05f);
            flash.Resize(-0.1f, 0.05f);

            // Whoever stands there is thrown into the air
            var shape = Stage.IsMonster(tile) ? Stage.Shape(tile) : null;
            for (float speed = 6; shape != null && (shape.Height > 0 || speed > 0); speed -= 0.5f)
            {
                shape.Height = Math.Max(0, shape.Height + speed);
                yield return 1;
            }

            yield return 24;
        }
    }

    sealed class Mine() : TrapShow(0)
    {
        protected override IEnumerable<int> OnGoOff(int tile)
        {
            var box = Stage.Box(tile);
            var halo = Halo(tile, 0.2f);
            int stars = ByStrength(10, 20);
            for (int step = 0; step < 96; step += 5)
            {
                for (int i = 0; i < stars; i++)
                {
                    float rise = Random(2.5f, 3), y = Random(0, 15);
                    Stage.Add(Star(Stage.Random(0, 2)), new Vector3(box.Middle + Random(-23, 23), y, box.Depth + Random(-2, 2)), Random(0.25f, 0.75f), ParticleLook.Glow)
                        .Lasting(Math.Max(1, (int)(box.Top / rise))).Moving(Random(-1.5f, 1.5f), rise, 0).Resize(-Random(1, 2) / 100, 0.02f);
                }

                yield return 5;
            }

            Remove(halo);
            Stage.Play(206);
            yield return Strike;
            yield return 32;
        }
    }

    /// <summary>Drops of life or magic fly to the thief.</summary>
    sealed class Theft(CombatGfx picture, ParticleLook colour) : SpellShow
    {
        protected override IEnumerable<int> OnHit(int tile)
        {
            Stage.Play(206);
            var shine = new List<SpellParticle>();
            for (int i = 3; i >= 1 && Stage.IsMonster(tile); i--)
            {
                var copy = Stage.Copy(tile, colour, 0.1f * i);
                copy.Opacity = 0.8f - 0.2f * i;
                shine.Add(copy);
            }

            var (from, to) = (Stage.Centre(tile), Stage.Centre(CasterTile));
            int longest = 0, count = ByStrength(16, 32);
            for (int i = 0; i < count; i++)
            {
                var drop = Fly(picture, Around(from, 15, 15, 2.5f), Around(to, 15, 15, 2.5f), 2.5f, out int steps, ParticleLook.Half);
                drop.Size = new Vector2(Random(0.5f, 1));
                drop.Circle(Random(10, 20), 90, i / (float)count, false);
                longest = Math.Max(longest, steps);
            }

            yield return longest + 4;
            Remove(shine);
        }
    }

    /// <summary>Energy comes from all sides, until the victim falls to dust.</summary>
    sealed class Gaze : SpellShow
    {
        readonly List<SpellParticle> _light = [];

        protected override IEnumerable<int> OnApproach(int tile)
        {
            var centre = Stage.Centre(tile);
            float Far() => Stage.Random(0, 1) == 0 ? Random(-45, -35) : Random(35, 45);
            for (int step = 0; step < 160; step++)
            {
                if (step % 40 == 0 && Stage.IsMonster(tile))
                    _light.Add(Stage.Copy(tile, ParticleLook.Glow));

                for (int i = ByStrength(8, 16); i > 0 && step % 4 == 0; i--)
                {
                    var from = centre + new Vector3(Far(), Far(), Far());
                    var (_, speed) = Way(from, Around(centre, 5, 5, 5), 1.75f);
                    Stage.Add(Spark(1), from, 0.5f, ParticleLook.Glow).Lasting(50).Moving(speed.X, speed.Y, speed.Z).Do(x =>
                    {
                        if (x.Life != 20)
                            return;

                        x.IsGone = true;
                        Stage.Add(CombatGfx.SplashOrange, x.Position, 0.25f, ParticleLook.Shine).Resize(-0.08f, 0.02f);
                    });
                }

                yield return 1;
            }

            Stage.Play(263);
            yield return 40;
            foreach (var copy in _light)
            {
                copy.IsGone = true;
                yield return 3;
            }
        }

        protected override IEnumerable<int> OnHit(int tile)
        {
            if (!Stage.IsMonster(tile))
                yield break;

            Stage.Play(264);
            var pieces = Dissolve(tile);
            foreach (int pause in LightenSky(0.6f))
                yield return pause;
            for (int step = 0; step < 72; step++)
            {
                Tremble(pieces, 0.05f);
                yield return 1;
            }

            foreach (var piece in pieces)
            {
                piece.Lasting(Stage.Random(96, 180)).Moving(Random(-0.3f, 0.3f), 0, Random(-0.3f, 0.3f)).Fall(Random(0.15f, 0.3f), 0.5f, 0.005f).Do(x =>
                {
                    if (x.Life != 25)
                        return;

                    x.IsGone = true;
                    Stage.Add(CombatGfx.SplashOrange, x.Position, 0.6f, ParticleLook.Glow).Resize(-0.12f, 0.02f);
                });
            }

            yield return 180;
        }
    }

    // ------------------------------------------------------------------ zombies

    sealed class Breeze(CombatGfx cloud) : SpellShow
    {
        protected override IEnumerable<int> OnApproach(int tile)
        {
            Fly(cloud, Stage.Centre(CasterTile), Stage.Centre(tile), 3, out int steps, ParticleLook.Half);
            yield return steps;
        }
    }
}
