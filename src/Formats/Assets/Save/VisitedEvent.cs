using System;
using SerdesNet;
using UAlbion.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Formats.Assets.Save;

/// <summary>
/// One entry of the conversation memory: the player asked someone about something and got an answer.
/// It is what the event_used query looks for, so that people don't introduce themselves twice.
/// </summary>
/// <param name="SpeakerType">0 = party member, 1 = NPC, 2 = monster</param>
/// <param name="Speaker">Number of the character sheet</param>
/// <param name="Type">What the player did</param>
/// <param name="Value">Depends on the type: position of the word in the merged dictionary (see
/// IWordLookup.GetMergedIndex), item number, or text number * 256 + number of the answer. Zero for the rest.</param>
public record VisitedEvent(byte SpeakerType, ushort Speaker, ActionType Type, ushort Value)
{
    public const int SizeOnDisk = 6;

    public VisitedEvent(SheetId speaker, ActionType type, ushort value)
        : this(GetSpeakerType(speaker), (ushort)speaker.Id, type, value) { }

    static byte GetSpeakerType(SheetId id) => id.Type switch
    {
        AssetType.PartySheet => 0,
        AssetType.NpcSheet => 1,
        AssetType.MonsterSheet => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Expected a character sheet")
    };

    public static VisitedEvent Serdes(SerdesName n, VisitedEvent u, AssetMapping mapping, ISerdes s)
    {
        ArgumentNullException.ThrowIfNull(s);

        s.Begin();
        u = new VisitedEvent(
            s.UInt8(nameof(SpeakerType), u?.SpeakerType ?? 0),
            s.UInt16(nameof(Speaker), u?.Speaker ?? 0),
            s.EnumU8(nameof(Type), u?.Type ?? 0),
            s.UInt16(nameof(Value), u?.Value ?? 0));

        if (s.IsCommenting())
            s.Comment(u.ToString());

        s.End();
        return u;
    }
}
