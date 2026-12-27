using UAlbion.Config;
using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Formats.MapEvents;

public class EventSource
{
    public EventSource(AssetId assetId, TriggerType trigger, int x = 0, int y = 0)
    {
        // Trigger = TalkTo for NPC, UseItem for item, Action for event set, Default for none
        AssetId = assetId;
        Trigger = trigger;
        X = x;
        Y = y;
    }

    public AssetId AssetId { get; }
    public TriggerType Trigger { get; }
    public int X { get; }
    public int Y { get; }

    /// <summary>Who has come to the square, if somebody else than the party has set off its events</summary>
    public int NpcNumber { get; init; }
    public override string ToString() => $"ESrc({Trigger} {AssetId} @ ({X},{Y}))";
}