using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Base;
using UAlbion.Config;
using UAlbion.Game.Combat;
using Xunit;

namespace UAlbion.Game.Tests;

/// <summary>How much there is to see of four spells depends on the level of detail in the options (COMMAG0.C, COMMAG3.C)</summary>
public class CombatDetailTests
{
    /// <summary>A battlefield without pictures that counts what is put on it</summary>
    sealed class Stage(int detail) : ISpellStage
    {
        readonly Random _random = new(1);
        readonly List<SpellParticle> _particles = [];
        public List<(CombatGfx Picture, ParticleLook Look)> Added { get; } = [];
        public int Detail => detail;
        public Vector3 Ground(int tile) => new(tile * 20, 0, 0);
        public Vector3 Centre(int tile) => new(tile * 20, 40, 0);
        public ParticleBox Box(int tile) => new(tile * 20 - 30, tile * 20 + 30, 0, 80, 0);
        public bool IsMonster(int tile) => true;
        public bool IsBody(int tile, float x, float y) => true;
        public SpellParticle Copy(int tile, ParticleLook look, float larger = 0) => new();
        public MonsterShape Shape(int tile) => new();
        public float Root(CombatGfx picture, int frame) => 0;
        public void Play(int sample) { }
        public void Tint(ParticleLook colour, float opacity) { }
        public int Random(int first, int last) => _random.Next(first, last + 1);

        public SpellParticle Add(CombatGfx picture, Vector3 position, float size = 1, ParticleLook look = ParticleLook.Solid, Vector2? anchor = null)
        {
            Added.Add((picture, look));
            var particle = new SpellParticle { Position = position, Size = new Vector2(size), Look = look };
            _particles.Add(particle);
            return particle;
        }

        public void Step()
        {
            foreach (var particle in _particles.ToList())
                particle.Step();
        }
    }

    static List<(CombatGfx Picture, ParticleLook Look)> Cast(Spell spell, int detail)
    {
        AssetMapping.GlobalIsThreadLocal = true;
        AssetMapping.Global.Clear().RegisterAssetType(typeof(Spell), AssetType.Spell);
        var stage = new Stage(detail);
        var show = SpellShows.Create(spell).On(stage, 25, 100);
        int[] tiles = [1, 2, 3];
        void Play(Action part)
        {
            part();
            for (int i = 0; i < 2000 && show.IsPlaying; i++)
            {
                show.Step();
                stage.Step();
            }

            Assert.False(show.IsPlaying);
        }

        Play(() => show.Begin(tiles));
        foreach (int tile in tiles)
        {
            Play(() => show.Approach(tile));
            Play(() => show.Hit(tile));
        }

        Play(() => show.End(tiles));
        return stage.Added;
    }

    static bool IsSpark((CombatGfx Picture, ParticleLook Look) x) => x.Picture.ToString().StartsWith("ShrinkParticle", StringComparison.Ordinal);

    [Theory]
    [InlineData(Spell.BlindingSpark, 3, 3 * 8 * 60)] // Three beams one after the other, sparks from level 3 on
    [InlineData(Spell.BlindingRay, 5, 3 * 13 * 20)]
    [InlineData(Spell.BlindingStorm, 5, 3 * 13 * 6)]
    public void SparksOfTheBeamsTest(Spell spell, int least, int sparks)
    {
        var counts = Enumerable.Range(1, 5).Select(x => Cast(spell, x).Count(IsSpark)).ToArray();
        for (int level = 1; level <= 5; level++)
            Assert.Equal(counts[0] + (level >= least ? sparks : 0), counts[level - 1]); // The seed of the Triifalai sprays its own
    }

    [Fact]
    public void ThunderstormTest()
    {
        var levels = Enumerable.Range(1, 5).Select(x => Cast(Spell.Thunderstorm, x)).ToArray();
        const int bolts = 6; // Of the strongest one
        Assert.All(levels, x => Assert.Equal(bolts, x.Count(y => y.Picture == CombatGfx.Lightning)));
        Assert.Equal([0, bolts, bolts, bolts, 3 * bolts], levels.Select(x => x.Count(y => y.Picture == CombatGfx.ElectricStone))); // Ball of energy, then its halo
        Assert.Equal([false, false, true, true, true], levels.Select(x => x.Any(y => y.Picture == CombatGfx.PlasmaBolt))); // The ground shines
        Assert.Equal([false, false, false, true, true], levels.Select(x => x.Any(IsSpark)));
    }
}
