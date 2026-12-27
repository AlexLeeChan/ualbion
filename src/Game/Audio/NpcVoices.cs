using System;
using System.Collections.Generic;
using UAlbion.Config;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Audio;

/// <summary>
/// The sounds of people and monsters (NPCSOUND.C): one that is always there, one while they move, one when they discover the party and one
/// while they are after it. Which set of sounds somebody has is part of the map, see <see cref="AmbientSoundSets"/>.
/// </summary>
public sealed class NpcVoices : GameComponent
{
    const int TicksOfMoving = 6; // Whoever stands still for so long doesn't move any more
    const byte Waiting = 0; // States of a hunter, on all maps
    const byte Strolling = 2;

    sealed class Voice
    {
        public readonly int[] Sounds = [-1, -1, -1, -1];
        public float X, Y;
        public int TicksSinceMove = TicksOfMoving;
        public bool WasHunting;
    }

    readonly Func<SoundMixer> _getMixer;
    readonly Dictionary<int, Voice> _voices = [];

    public NpcVoices(Func<SoundMixer> getMixer)
    {
        _getMixer = getMixer;
        On<FastClockEvent>(_ => Update());
    }

    /// <summary>To be called when all sounds of places are removed</summary>
    public void Forget() => _voices.Clear();

    void Update()
    {
        if (TryResolve<IGameState>() is not { Npcs: not null } state || _getMixer() is not { LocatedOn: true } mixer)
            return;

        bool is3D = TryResolve<IMapManager>()?.Current?.MapType == MapType.ThreeD;
        for (int i = 0; i < state.Npcs.Count; i++)
        {
            var npc = state.Npcs[i];
            _voices.TryGetValue(i, out var voice);
            if (npc == null || npc.Id.IsNone && npc.SpriteOrGroup.IsNone || state.IsNpcDisabled(MapId.None, (byte)i) || !AmbientSoundSets.HasAny(npc.Sound))
            {
                if (voice != null)
                {
                    for (int slot = 0; slot < voice.Sounds.Length; slot++)
                        Remove(voice, slot);
                    _voices.Remove(i);
                }

                continue;
            }

            var (x, y) = is3D ? (npc.X + 0.5f, npc.Y + 0.5f) : (npc.X, (float)npc.Y);
            if (voice == null)
                _voices[i] = voice = new Voice { X = x, Y = y };

            voice.TicksSinceMove = (voice.X, voice.Y) == (x, y) ? voice.TicksSinceMove + 1 : 0;
            (voice.X, voice.Y) = (x, y);
            bool isMoving = voice.TicksSinceMove < TicksPerField(npc) + TicksOfMoving;
            bool isHunting = npc.MovementType == NpcMovement.ChaseParty && npc.Unk29 is not (Waiting or Strolling);

            Set(voice, npc, AmbientSoundSets.SlotAmbient, true);
            Set(voice, npc, AmbientSoundSets.SlotMovement, isMoving);
            Set(voice, npc, AmbientSoundSets.SlotChaseLoop, isHunting);
            if (isHunting && !voice.WasHunting)
                Add(voice, npc, AmbientSoundSets.SlotChaseAlert);
            voice.WasHunting = isHunting;

            foreach (int sound in voice.Sounds)
                mixer.MoveLocated(sound, x, y);
        }

        return;

        static int TicksPerField(NpcState _) => 48; // The slowest ones need so long for a field

        void Set(Voice voice, NpcState npc, int slot, bool on)
        {
            if (!on) Remove(voice, slot);
            else if (voice.Sounds[slot] < 0) voice.Sounds[slot] = Add(voice, npc, slot);
        }

        int Add(Voice voice, NpcState npc, int slot)
        {
            var entry = AmbientSoundSets.Get(npc.Sound, slot);
            if (entry.IsEmpty)
                return -1;

            int sound = mixer.AddLocated(new SampleId(AssetType.Sample, entry.SampleId), entry.Priority, entry.Volume, entry.Probability, entry.Frequency, voice.X, voice.Y);
            return entry.Probability == 0 ? -1 : sound; // Those that play once end by themselves
        }

        void Remove(Voice voice, int slot)
        {
            if (voice.Sounds[slot] < 0)
                return;

            mixer.RemoveLocated(voice.Sounds[slot]);
            voice.Sounds[slot] = -1;
        }
    }
}
