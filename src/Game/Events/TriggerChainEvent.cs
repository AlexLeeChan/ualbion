using System;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.Events;

public class TriggerChainEvent : IEvent
{
    public TriggerChainEvent(IEventSet eventSet, ushort entryPoint, EventSource source)
    {
        EventSet = eventSet;
        Source = source ?? throw new ArgumentNullException(nameof(source));
        EntryPoint = entryPoint;
    }

    public IEventSet EventSet { get; }

    /// <summary>Wrong data or a damaged saved game must not end the program. Whoever runs the chain says so and does nothing.</summary>
    public bool IsMissing => EventSet == null || EntryPoint >= EventSet.Events.Count;
    public ushort EntryPoint { get; }
    public EventSource Source { get; }
    public EventAction Action { get; init; } // Only for chains that react to an action
    public AssetId? UsedItem { get; init; } // Only if the player used something on the map
    public bool IgnoreDisabled { get; init; } // Scripts can run chains that have been switched off

    public override string ToString()
    {
        var builder = new UnformattedScriptBuilder(false);
        Format(builder);
        return builder.Build();
    }

    public void Format(IScriptBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (IsMissing)
        {
            builder.Append($"Triggering missing event {EntryPoint} of {EventSet?.Id.ToString() ?? "nothing"} due to {Source}");
            return;
        }

        builder.Append("Triggering chain ");
        builder.Append(EventSet.Id);
        builder.Append(":");
        builder.Append(EventSet.GetChainForEvent(EntryPoint));
        builder.Append(" due to ");
        builder.Append(Source);
        builder.Append(" (first event ");
        builder.Append(EventSet.Events[EntryPoint]);
        builder.Append(")");
    }
}