using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Magic;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

/// <summary>Let the player choose one of the spells that somebody knows, for an order</summary>
public record ShowCombatSpellMenuEvent(SheetId Actor) : EventRecord;

/// <summary>Let the player choose one of the magic things that somebody carries, for an order</summary>
public record ShowCombatItemMenuEvent(SheetId Actor) : EventRecord;

/// <summary>The player has chosen what somebody shall do. The battle asks for the square if the order needs one.</summary>
public record BeginCombatTargetPickEvent(SheetId Actor, CombatAction Action, SpellId Spell = default, ItemId Item = default, ItemSlotId? Slot = null) : EventRecord;

/// <summary>Raised by LogicalCombatTile when a combat grid tile is left-clicked.</summary>
[Event("combat_pick", "Click on a square of the tactical map")]
public record CombatTilePickedEvent([property: EventPart("tile")] int TileIndex) : EventRecord;

/// <summary>The player doesn't want to choose a square after all</summary>
public record CancelCombatPickEvent : EventRecord;

/// <summary>Everything in front of the party comes one row closer</summary>
[Event("combat_advance_party", "The party moves one row forward (the combat menu's Advance option)")]
public record CombatAdvancePartyEvent : EventRecord;

/// <summary>
/// The lists of spells and magic items that an order can be about. Attached by <see cref="Battle"/> so its lifetime
/// matches the combat.
/// </summary>
public class CombatActionPicker : GameComponent
{
    public CombatActionPicker()
    {
        OnAsync<ShowCombatSpellMenuEvent>(e => ChooseSpell(e.Actor));
        OnAsync<ShowCombatItemMenuEvent>(e => ChooseThing(e.Actor));
    }

    async AlbionTask ChooseSpell(SheetId actor)
    {
        if (Find(actor) is not { } member)
            return;

        var choices = SpellChoice.ListFor(member.Effective, SpellEnvironments.Combat, Assets.LoadSpell);
        int choice = choices.Count == 0 ? -1 : await RaiseQueryA(new SpellPromptEvent(choices));
        if (choice >= 0)
            Raise(new BeginCombatTargetPickEvent(actor, CombatAction.CastSpell, choices[choice].Spell.Id));
    }

    async AlbionTask ChooseThing(SheetId actor)
    {
        if (Find(actor) is not { } member)
            return;

        var prompt = ItemPromptEvent.ForThingsOf(member.Effective.Inventory, new StringId((TextId)Base.SystemText.MapPopup_UseWhichItem), slot =>
            Assets.LoadItem(slot.Item).Spell.IsNone ? Base.SystemText.Magic_ThisIsNotAMagicalItem
            : slot.Charges == 0 ? Base.SystemText.Magic_ItemHasNoChargesLeft
            : TextId.None);

        int choice = await RaiseQueryA(prompt);
        if (choice < 0)
            return;

        var thing = prompt.Options[choice];
        Raise(new BeginCombatTargetPickEvent(actor, CombatAction.UseItem, Assets.LoadItem(thing.Slot.Item).Spell, thing.Slot.Item, thing.Id));
    }

    IPlayer Find(SheetId id) => Resolve<IParty>().StatusBarOrder.FirstOrDefault(x => x.Id.ToSheet() == id);
}
