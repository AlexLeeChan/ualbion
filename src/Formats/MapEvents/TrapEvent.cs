using System;
using SerdesNet;
using UAlbion.Api.Eventing;

namespace UAlbion.Formats.MapEvents;

[Event("trap")]
public class TrapEvent : MapEvent
{
    TrapEvent() { }

    public TrapEvent(byte condition, byte genderMask, TrapTarget target, byte memberNumber, ushort damage)
    {
        Condition = condition;
        GenderMask = genderMask;
        Target = target;
        MemberNumber = memberNumber;
        Damage = damage;
    }

    public static TrapEvent Serdes(TrapEvent e, ISerdes s)
    {
        ArgumentNullException.ThrowIfNull(s);
        e ??= new TrapEvent();
        e.Condition = s.UInt8(nameof(Condition), e.Condition);
        e.GenderMask = s.UInt8(nameof(GenderMask), e.GenderMask);
        e.Target = s.EnumU8(nameof(Target), e.Target);
        int zeroed = s.UInt8(null, 0);
        e.MemberNumber = s.UInt8(nameof(MemberNumber), e.MemberNumber);
        e.Damage = s.UInt16(nameof(Damage), e.Damage);
        zeroed += s.UInt16(null, 0);
        s.Assert(zeroed == 0, "TrapEvent: Expected fields 4, 8 to be 0");
        return e;
    }

    [EventPart("condition")] public byte Condition { get; private set; } // See PlayerCondition, 255 = none
    [EventPart("genders")] public byte GenderMask { get; private set; } // 1 = male, 2 = female, 4 = neuter
    [EventPart("target")] public TrapTarget Target { get; private set; }
    [EventPart("member")] public byte MemberNumber { get; private set; } // Number of the character, when aimed at a member
    [EventPart("damage")] public ushort Damage { get; private set; } // The victim takes between 50% and 100% of it

    public override MapEventType EventType => MapEventType.Trap;
}