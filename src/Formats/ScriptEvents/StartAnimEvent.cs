using UAlbion.Api.Eventing;

namespace UAlbion.Formats.ScriptEvents;

/// <summary>One script gives five parts, the last one has no meaning. For the modes see <see cref="MapEvents.PlayAnimationEvent"/></summary>
[Event("start_anim")] // USED IN SCRIPT
public class StartAnimEvent : Event
{
    public StartAnimEvent(int animationId, int x, int y, int mode, int? unk5) { AnimationId = animationId; X = x; Y = y; Mode = mode; Unk5 = unk5; }
    [EventPart("id ")] public int AnimationId { get; }
    [EventPart("x ")] public int X { get; }
    [EventPart("y ")] public int Y { get; }
    [EventPart("mode ")] public int Mode { get; }
    [EventPart("unk5", true)] public int? Unk5 { get; }
}