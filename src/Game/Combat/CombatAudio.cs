using System;
using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.Combat;

/// <summary>
/// The sound of a blow that does some damage. Everything else is silent: only a text tells that somebody has missed. The
/// spells have sounds of their own, see <see cref="SpellShows"/>.
/// </summary>
public class CombatAudio : Component
{
    public CombatAudio()
    {
        On<CombatHitEvent>(e =>
        {
            if (e.Amount <= 0)
                return; // swings/misses/absorbed hits show text only (docs/re/RE_COMBATAUDIO.md)

            // Sample 268 is the shared HIT thud, played on EVERY damaging hit — not a death
            // scream (fcn.0004dec9 plays it before the LP check; death adds no extra sound).
            // Party-side victims at vol 100 / 11025 Hz, monsters at vol 60 / 15000 Hz,
            // both with the original's ±50 variation on volume/pitch.
            bool isPartyTile = e.TileIndex / SavedGame.CombatColumns >= SavedGame.CombatRowsForMobs;
            var rng = TryResolve<IRandom>();
            int jitter = rng == null ? 0 : rng.Generate(101) - 50; // -50..50, the "variation 50" knob
            if (isPartyTile)
                Play(Base.Sample.DeathScream, (byte)Math.Clamp(100 + jitter / 4, 1, 127), (ushort)(11025 + jitter * 25));
            else
                Play(Base.Sample.DeathScream, (byte)Math.Clamp(60 + jitter / 4, 1, 127), (ushort)(15000 + jitter * 25));
        });

    }

    void Play(Base.Sample sample, byte volume, ushort frequency)
        => Raise(new SoundEffectEvent(sample, 100, volume, 0, frequency, SoundMode.GlobalOneShot));
}
