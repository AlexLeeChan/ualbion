using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats.Assets.Inv;

using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Input;
using UAlbion.Game.Scenes;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Combat;

public class LogicalCombatTile : UiElement
{
    class NopEvent : Event { }

    readonly int _tileIndex;
    readonly IReadOnlyBattle _battle;
    readonly VisualCombatTile _visual;
    bool _isPicking; // The player has to choose a square for an order

    public LogicalCombatTile(int tileIndex, IReadOnlyBattle battle)
    {
        On<CombatSquaresEvent>(e => _isPicking = (e.Allowed | e.Refused) != 0);

        _tileIndex = tileIndex;
        _battle = battle ?? throw new ArgumentNullException(nameof(battle));

        _visual = AttachChild(new VisualCombatTile(tileIndex, battle))
            .OnClick(() => Raise(new CombatTilePickedEvent(_tileIndex))) // Completes any pending target pick
            .OnDoubleClick(OnDoubleClick)
            .OnRightClick(OnRightClick)
            .OnHover(Hover)
            .OnBlur(Blur);
    }

    public override string ToString() => $"CombatTile:{_tileIndex}";

    void Blur()
    {
        Raise(new HoverTextEvent(null));
        Raise(new CombatTargetHighlightEvent(0));
    }

    /// <summary>Who is it, how is he, and what is he going to do?</summary>
    void Hover()
    {
        var occupant = _battle.GetTile(_tileIndex);
        if (occupant?.Effective == null)
            return;

        var name = occupant.Effective.GetName(ReadVar(V.User.Gameplay.Language));
        bool isMember = occupant.SheetId.Type == AssetType.PartySheet;
        if (!isMember && !CombatBuffs.ViewOfLife)
        {
            Raise(new HoverTextEvent(new LiteralText(name)));
            return;
        }

        var order = _battle.GetOrder(occupant);
        var text = $"{name} ({_battle.GetLifePoints(occupant)} / {occupant.Effective.Combat.LifePoints.Max})";
        if (isMember && order.Action == CombatAction.CastSpell && Assets.LoadSpell(order.Spell) is { } spell)
            text += $" : {Assets.LoadStringSafe(spell.Name)}";

        Raise(new HoverTextEvent(new LiteralText(text)));
        if (isMember && !_isPicking && order.Action is not (CombatAction.None or CombatAction.Retreat) && order.Target != _tileIndex)
            Raise(new CombatTargetHighlightEvent(GetTargetSquares(order)));
    }

    uint GetTargetSquares(CombatOrder order)
    {
        var targets = order.Action is CombatAction.CastSpell or CombatAction.UseItem ? Assets.LoadSpell(order.Spell)?.Targets ?? 0 : 0;
        if ((targets & Formats.Assets.SpellTargets.AllMonsters) != 0)
            return CombatGrid.MonsterArea;
        if ((targets & Formats.Assets.SpellTargets.RowOfMonsters) != 0)
            return CombatGrid.RowOf(order.Target);
        return CombatGrid.Bit(order.Target);
    }

    void OnDoubleClick()
    {
        var occupant = _battle.GetTile(_tileIndex);
        if (!_isPicking && occupant?.SheetId.Type == AssetType.PartySheet)
            Raise(new Events.Inventory.InventoryOpenEvent(new PartyMemberId(AssetType.PartyMember, occupant.SheetId.Id)));
    }

    bool IsMagicItem(IReadOnlyItemSlot slot)
    {
        if (slot.Item.IsNone || slot.Item.Type != AssetType.Item)
            return false;

        var item = Assets.LoadItem(slot.Item);
        if (item == null)
            return false;

        return !item.Spell.IsNone && slot.Charges > 0;
    }

    void OnRightClick()
    {
        if (_isPicking)
        {
            Raise(new CancelCombatPickEvent());
            return;
        }

        var contents = _battle.GetTile(_tileIndex);
        var sheet = contents?.Effective;

        var tf = Resolve<ITextFormatter>();
        var window = Resolve<IGameWindow>();
        var cursorManager = Resolve<ICursorManager>();

        var playerName = sheet?.GetName(ReadVar(V.User.Gameplay.Language));
        IText heading = playerName == null
            ? tf.Center().NoWrap().Fat().Format(Base.SystemText.Combat_Combat)
            : tf.Center().NoWrap().Fat().Format(playerName);

        IText S(TextId textId, bool disabled = false)
            => tf
                .Center()
                .NoWrap()
                .Ink(disabled ? Base.Ink.Yellow : Base.Ink.White)
                .Format(textId);

        // Drop (Yellow inactive when critical)
        // Examine
        // Use (e.g. torch)
        // Drink
        // Activate (compass, clock, monster eye)
        // Activate spell (if has spell, yellow if combat spell & not in combat etc)
        // Read (e.g. metal-magic knowledge, maps)

        var options = new List<ContextMenuOption>();

        // What isn't possible now is shown in another colour, and explains why
        void Order(Base.SystemText text, CombatAction action, IEvent whenPossible)
        {
            var obstacle = _battle.GetObstacle(contents, action);
            options.Add(obstacle == null
                ? new ContextMenuOption(S(text), whenPossible, ContextMenuGroup.Actions)
                : new ContextMenuOption(S(text, true), new DescriptionTextEvent(tf.Format(obstacle.Value)), ContextMenuGroup.Actions, true));
        }

        if (sheet?.Type == CharacterType.Party)
        {
            var actor = contents.SheetId;
            var conditions = _battle.GetConditions(contents);

            // Nobody listens to orders in panic
            if ((conditions & CombatConditions.OutOfControl) == 0)
            {
                Order(Base.SystemText.Combat_DoNothing, CombatAction.None, new QueueCombatActionEvent(actor, CombatAction.None, -1));
                Order(Base.SystemText.Combat_Attack, CombatAction.Melee, new BeginCombatTargetPickEvent(actor, CombatAction.Melee));
                Order(Base.SystemText.Combat_Move, CombatAction.Move, new BeginCombatTargetPickEvent(actor, CombatAction.Move));

                if (sheet.Magic.SpellClasses != 0 && (conditions & CombatConditions.NoMagic) == 0)
                {
                    options.Add(sheet.Magic.KnownSpells.Count > 0
                        ? new ContextMenuOption(S(Base.SystemText.Combat_UseMagic), new ShowCombatSpellMenuEvent(actor), ContextMenuGroup.Actions)
                        : new ContextMenuOption(S(Base.SystemText.Combat_UseMagic, true), new DescriptionTextEvent(tf.Format(Base.SystemText.PartyPopup_DoesNotKnowAnySpellsYet)), ContextMenuGroup.Actions, true));
                }

                if (sheet.Inventory.EnumerateAll().Any(IsMagicItem))
                    Order(Base.SystemText.Combat_UseMagicItem, CombatAction.UseItem, new ShowCombatItemMenuEvent(actor));

                if (CombatGrid.Row(_tileIndex) == CombatGrid.LastRow)
                    Order(Base.SystemText.Combat_Flee, CombatAction.Retreat, new QueueCombatActionEvent(actor, CombatAction.Retreat, -1));
            }

            if (_battle.CanAdvance)
                options.Add(new ContextMenuOption(S(Base.SystemText.Combat_AdvanceParty), new CombatAdvancePartyEvent(), ContextMenuGroup.Actions2));
        }

        options.Add(new ContextMenuOption(
            S(Base.SystemText.Combat_Observe),
            new ObserveCombatEvent(),
            ContextMenuGroup.System));

        options.Add(new ContextMenuOption(
            S(Base.SystemText.MapPopup_MainMenu),
            new PushSceneEvent(SceneId.MainMenu),
            ContextMenuGroup.System));


        var uiPosition = window.PixelToUi(cursorManager.Position);
        Raise(new ContextMenuEvent(uiPosition, heading, options));
    }
}
