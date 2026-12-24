using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>Let the player choose one of several things. The result is the index, or -1 if he doesn't want any of it.</summary>
public class ItemPromptEvent(StringId prompt, IReadOnlyList<ItemPromptOption> options) : GameEvent, IQueryEvent<int>
{
    public StringId Prompt { get; } = prompt;
    public IReadOnlyList<ItemPromptOption> Options { get; } = options;
}

/// <summary>A thing and, if it can't be chosen, the reason</summary>
public record ItemPromptOption(ItemSlotId Id, IReadOnlyItemSlot Slot, TextId Refusal);
