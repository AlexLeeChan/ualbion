using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Combat;

/// <summary>Opens a context menu listing the actor's known spells (UseMagic).</summary>
public record ShowCombatSpellMenuEvent(SheetId Actor) : EventRecord;

/// <summary>Opens a context menu listing the actor's charged magic items (UseMagicItem).</summary>
public record ShowCombatItemMenuEvent(SheetId Actor) : EventRecord;

/// <summary>The player has chosen what somebody shall do. The battle asks for the square if the order needs one.</summary>
public record BeginCombatTargetPickEvent(SheetId Actor, CombatAction Action, SpellId Spell = default, ItemId Item = default) : EventRecord;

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
        On<ShowCombatSpellMenuEvent>(e => ShowSpellMenu(e.Actor));
        On<ShowCombatItemMenuEvent>(e => ShowItemMenu(e.Actor));
    }

    void ShowSpellMenu(SheetId actor)
    {
        var sheet = Resolve<IGameState>().GetSheet(actor);
        if (sheet == null)
            return;

        var tf = Resolve<ITextFormatter>();
        var options = new List<ContextMenuOption>();
        foreach (var spellId in sheet.Magic.KnownSpells)
        {
            var spell = Assets.LoadSpell(spellId);
            if (spell == null)
                continue;

            // Only combat-capable spells; SP gating: grey out unaffordable later (first
            // pass lists all known combat spells).
            if ((spell.Environments & Formats.Assets.SpellEnvironments.Combat) == 0)
                continue;

            var name = spell.Name.IsNone
                ? tf.Center().NoWrap().Format(spellId.ToString())
                : tf.Center().NoWrap().Format((TextId)spell.Name);
            options.Add(new ContextMenuOption(
                name,
                new BeginCombatTargetPickEvent(actor, CombatAction.CastSpell, spellId),
                ContextMenuGroup.Actions));
        }

        if (options.Count == 0)
            return;

        ShowMenu(tf.Center().NoWrap().Fat().Format(Base.SystemText.Combat_UseMagic), options);
    }

    void ShowItemMenu(SheetId actor)
    {
        var sheet = Resolve<IGameState>().GetSheet(actor);
        if (sheet == null)
            return;

        var tf = Resolve<ITextFormatter>();
        var options = new List<ContextMenuOption>();
        foreach (var slot in sheet.Inventory.EnumerateAll())
        {
            if (slot.Item.IsNone || slot.Item.Type != Config.AssetType.Item)
                continue;

            var item = Assets.LoadItem(slot.Item);
            if (item == null || item.Spell.IsNone || slot.Charges == 0)
                continue;

            var name = tf.Center().NoWrap().Format(item.Name);
            options.Add(new ContextMenuOption(
                name,
                new BeginCombatTargetPickEvent(actor, CombatAction.UseItem, item.Spell, slot.Item),
                ContextMenuGroup.Actions));
        }

        if (options.Count == 0)
            return;

        ShowMenu(tf.Center().NoWrap().Fat().Format(Base.SystemText.Combat_UseMagicItem), options);
    }

    void ShowMenu(IText heading, List<ContextMenuOption> options)
    {
        var window = Resolve<Core.IGameWindow>();
        var cursorManager = Resolve<Input.ICursorManager>();
        var uiPosition = window.PixelToUi(cursorManager.Position);
        Raise(new ContextMenuEvent(uiPosition, heading, options));
    }
}
