using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>Let the player choose one of several things. The result is the index, or -1 if he doesn't want any of it.</summary>
public class ItemPromptEvent(StringId prompt, IReadOnlyList<ItemPromptOption> options) : GameEvent, IQueryEvent<int>
{
    public StringId Prompt { get; } = prompt;
    public IReadOnlyList<ItemPromptOption> Options { get; } = options;

    /// <summary>Everything somebody carries, first what he wears</summary>
    public static ItemPromptEvent ForThingsOf(IInventory inventory, StringId prompt, Func<IReadOnlyItemSlot, TextId> getRefusal = null) =>
        new(prompt, Enumerable.Range(0, inventory.Slots.Count)
            .Select(x => (Id: (ItemSlotId)x, Slot: inventory.Slots[x]))
            .Where(x => x.Slot.Item.Type == AssetType.Item)
            .OrderBy(x => x.Id.IsBodyPart() ? 0 : 1)
            .Select(x => new ItemPromptOption(x.Id, x.Slot, getRefusal?.Invoke(x.Slot) ?? TextId.None))
            .ToArray());
}

/// <summary>A thing and, if it can't be chosen, the reason</summary>
public record ItemPromptOption(ItemSlotId Id, IReadOnlyItemSlot Slot, TextId Refusal);
