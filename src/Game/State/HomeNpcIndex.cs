using UAlbion.Formats.Ids;

namespace UAlbion.Game.State;

/// <summary>
/// The "home NPC index" used by RemovePartyMember (Unk6) / CharacterSheet+0x1C to identify a
/// recruited party member's walking NPC on its home map, so leaving the party can clear the
/// RemovedNpcs bit the recruit chain set and the NPC reappears (RE 5D §6).
///
/// It is the number of his flag in the saved game: <c>(mapId−1)*96 + slot</c>, as the numbers of the
/// maps begin with 1. Edjirr/Sira = (281−1)*96 + 8 = 26888. 0 = "no home NPC".
/// </summary>
public static class HomeNpcIndex
{
    public const int NpcsPerMap = 96; // matches SavedGame.NpcCountPerMap / RemovedNpcs stride

    /// <summary>Encode a (map, slot) into the script-literal form: (mapId−1)*96 + slot.</summary>
    public static ushort Encode(MapId map, int slot) => (ushort)((map.Id - 1) * NpcsPerMap + slot);

    /// <summary>
    /// Decode a non-zero script home-index (Unk6) into the remake MapId + npc slot to pass to
    /// SetNpcDisabled.
    /// Returns false for 0.
    /// </summary>
    public static bool TryDecode(ushort index, out MapId map, out byte slot)
    {
        if (index == 0)
        {
            map = MapId.None;
            slot = 0;
            return false;
        }

        map = new MapId(index / NpcsPerMap + 1);
        slot = (byte)(index % NpcsPerMap);
        return true;
    }
}
