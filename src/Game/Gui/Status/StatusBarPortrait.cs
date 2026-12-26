using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Input;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Status;

public class StatusBarPortrait : UiElement
{
    // Where the sign of an illness lies on the portrait
    static readonly Rectangle SickSign = new(14, 11, 14, 13);

    readonly UiSpriteElement _portrait;
    readonly UiSpriteElement _sick;
    readonly DamageSign _damage;
    float _damageSeconds;
    readonly StatusBarHealthBar _health;
    readonly StatusBarHealthBar _mana;
    readonly int _order;
    bool _isClickTimerPending;

    public StatusBarPortrait(int order)
    {
        _order = order;
        _portrait = AttachChild(new UiSpriteElement(Base.Portrait.Tom));
        _sick = AttachChild(new UiSpriteElement((SpriteId)Base.CoreGfx.CharEffect3) { IsActive = false });
        _damage = AttachChild(new DamageSign());
        _health = AttachChild(new StatusBarHealthBar(order, true));
        _mana = AttachChild(new StatusBarHealthBar(order, false));

        On<PartyChangedEvent>(_ => { LoadSprite(); UpdateConditionEffect(); }); // refresh the overlay on swap/load too
        On<PostEngineUpdateEvent>(_ => UpdateConditionEffect()); // The clock of the game stands still in a fight
        On<LifePointsChangedEvent>(e =>
        {
            if (PartyMember?.Id != e.MemberId)
                return;

            _damage.Show(Math.Abs(e.Amount), e.Amount > 0);
            _damageSeconds = 1;
        });
        On<EngineUpdateEvent>(e =>
        {
            if (_damageSeconds > 0 && (_damageSeconds -= e.DeltaSeconds) <= 0)
                _damage.IsActive = false;
        });
        On<UiLeftClickEvent>(OnClick);
        On<UiRightClickEvent>(OnRightClick);
        On<HoverEvent>(Hover);
        On<BlurEvent>(_ =>
        {
            _portrait.Flags = 0;
            Raise(new HoverTextEvent(null));
        });
    }

    void OnRightClick(UiRightClickEvent e)
    {
        var member = PartyMember;
        if (member == null)
            return;

        e.Propagating = false;
        if (TryResolve<IInventoryManager>()?.PutItemInHandBack() == true)
            return;

        var party = Resolve<IParty>();
        var window = Resolve<IGameWindow>();
        var cursorManager = Resolve<ICursorManager>();
        var tf = Resolve<ITextFormatter>();

        var heading = new LiteralText(
            new TextBlock(Assets.LoadCharacterName(member.Apparent))
            {
                Style = TextStyle.Fat,
                Alignment = TextAlignment.Center
            });

        IText S(TextId textId) => tf.Center().NoWrap().Format(textId);

        // Grey if he isn't able to do it, and tells why when it is clicked (Party_member_PUM_evaluator)
        ContextMenuOption Option(TextId name, IEvent e, PlayerConditions obstacles, TextId reason) => (member.Effective.Combat.Conditions & obstacles) == 0
            ? new ContextMenuOption(S(name), e, ContextMenuGroup.Actions)
            : new ContextMenuOption(tf.Center().NoWrap().Ink(Base.Ink.Gray).Format(name), new HoverTextEvent(tf.Format(reason)), ContextMenuGroup.Actions, true);

        var uiPosition = window.PixelToUi(cursorManager.Position);
        var options = new List<ContextMenuOption>
        {
            Option(Base.SystemText.PartyPopup_CharacterScreen, new InventoryOpenEvent(member.Id), PlayerConditions.Fleeing, Base.SystemText.PartyPopup_ThisBackpackIsNotAvailableNow)
        };

        // In a fight it is an order. Nobody can concentrate on magic when he is mad, asleep and so on.
        bool canConcentrate = (member.Effective.Combat.Conditions & Game.Combat.CombatConditions.NoMagic) == 0;
        if (member.Effective.Magic.SpellClasses != 0 && canConcentrate && TryResolve<Game.Combat.ICombatManager>()?.IsFighting != true)
        {
            options.Add(member.Effective.Magic.KnownSpells.Any()
                ? new ContextMenuOption(S(Base.SystemText.PartyPopup_UseMagic), new Magic.ShowMagicMenuEvent(member.Id), ContextMenuGroup.Actions)
                : new ContextMenuOption(
                    tf.Center().NoWrap().Ink(Base.Ink.Yellow).Format(Base.SystemText.PartyPopup_UseMagic),
                    new DescriptionTextEvent(tf.Format(Base.SystemText.PartyPopup_DoesNotKnowAnySpellsYet)),
                    ContextMenuGroup.Actions,
                    true));
        }

        if (member.Id != party.Leader.Id)
        {
            options.Add(Option(
                Base.SystemText.PartyPopup_MakeLeader,
                new SetPartyLeaderEvent(member.Id, 3, 0), // unk2/3 are engine-ignored (RE 5D: handler reads only the member id)
                PlayerConditionMasks.CannotLead,
                Base.SystemText.PartyPopup_CannotLeadThePartyNow));
        }

        if (member.Id != Base.PartyMember.Tom && TryResolve<ISceneManager>()?.ActiveSceneId is Scenes.SceneId.World2D or Scenes.SceneId.World3D)
        {
            options.Add(Option(
                Base.SystemText.PartyPopup_TalkTo,
                new StartPartyDialogueEvent(member.Id),
                PlayerConditionMasks.CannotTalk,
                Base.SystemText.PartyPopup_CannotTalkRightNow));
        }

        Raise(new ContextMenuEvent(uiPosition, heading, options));
    }

    protected override void Subscribed() => LoadSprite();
    public override Vector2 GetSize() => _portrait.GetSize() + new Vector2(0,6); // Add room for health + mana bars
    IPlayer PartyMember
    {
        get
        {
            var ordered = TryResolve<IParty>()?.StatusBarOrder;
            return ordered == null || _order >= ordered.Count ? null : ordered[_order];
        }
    }

    protected override int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);
        var party = Resolve<IParty>();
        var member = PartyMember;
        if (member == null)
            return order;

        bool highlighted = member.Id == party.Leader.Id;
        int maxOrder = order;
        var portraitExtents = new Rectangle(extents.X, extents.Y + (highlighted ? 0 : 3), extents.Width, extents.Height - 6);

        var centreX = (portraitExtents.Left + portraitExtents.Right) / 2;
        var centreY = (portraitExtents.Top + portraitExtents.Bottom) / 2;
        if ((int)PartyMember.StatusBarUiPosition.X != centreX || 
            (int)PartyMember.StatusBarUiPosition.Y != centreY)
        {
            Raise(new SetPlayerStatusUiPositionEvent(PartyMember.Id, centreX, centreY));
        }

        maxOrder = Math.Max(maxOrder, func(_portrait, portraitExtents, order, context));
        if (_sick.IsActive)
            maxOrder = Math.Max(maxOrder, func(_sick, new Rectangle(portraitExtents.X + SickSign.X, portraitExtents.Y + SickSign.Y, SickSign.Width, SickSign.Height), order + 1, context));
        if (_damage.IsActive)
            maxOrder = Math.Max(maxOrder, func(_damage, new Rectangle(portraitExtents.X - 1, extents.Y, 32, 32), order + 2, context));
        maxOrder = Math.Max(maxOrder, func(_health, new Rectangle(
                extents.X + 5,
                extents.Y + extents.Height - 7,
                extents.Width - 12,
                4),
            order, context));

        if (member.Apparent.Magic.SpellPoints.Max > 0)
        {
            maxOrder = Math.Max(maxOrder, func(_mana, new Rectangle(
                    extents.X + 5,
                    extents.Y + extents.Height - 4,
                    extents.Width - 12,
                    4),
                order, context));
        }

        return maxOrder;
    }

    void LoadSprite()
    {
        var portraitId = PartyMember?.Apparent.PortraitId;
        _portrait.IsActive = portraitId.HasValue;
        if (portraitId.HasValue)
            _portrait.Id = portraitId.Value;
    }

    // Whoever is unconscious is only a dark shape. Everybody else who isn't well has a sign on his portrait, whatever it is
    // that he suffers from (Display_party_member_portrait).
    void UpdateConditionEffect()
    {
        var conditions = PartyMember?.Apparent?.Combat?.Conditions ?? PlayerConditions.None;
        bool isDown = (conditions & PlayerConditions.Unconscious) != 0;
        _portrait.Silhouette = isDown ? CommonColor.BlueGrey2 : null;
        _sick.IsActive = _portrait.IsActive && conditions != 0 && !isDown;
    }

    void OnClick(UiLeftClickEvent e)
    {
        e.Propagating = false;

        if (_isClickTimerPending) // If they double-clicked...
        {
            var memberId = PartyMember?.Id;
            if(memberId.HasValue)
                Raise(new InventoryOpenEvent(memberId.Value));
            _isClickTimerPending = false; // Ensure the single-click behaviour doesn't happen.
        }
        else // For the first click, just start the double-click timer.
        {
            RaiseA(new WallClockTimerEvent(ReadVar(V.Game.Ui.ButtonDoubleClickIntervalSeconds))).OnCompleted(OnTimer);
            _isClickTimerPending = true;
        }
    }

    void OnTimer()
    {
        if (!_isClickTimerPending) // They've already double-clicked
            return;

        _isClickTimerPending = false;

        var inventoryManager = Resolve<IInventoryManager>();
        // ItemInHand.Item is a non-nullable ItemId struct, so the old `!= null` was ALWAYS
        // true — the give-item branch always fired and "make leader" never ran. Only divert
        // to give-item when an item is genuinely held.
        if (inventoryManager != null && !inventoryManager.ItemInHand.Item.IsNone)
        {
            Raise(new InventoryGiveItemEvent(PartyMember.Id));
            return;
        }

        var memberId = PartyMember?.Id;
        if (memberId.HasValue)
            Raise(new SetPartyLeaderEvent(memberId.Value, 3, 0)); // unk2/3 are engine-ignored (RE 5D)
    }

    void Hover(HoverEvent e)
    {
        e.Propagating = false;
        _portrait.Flags = SpriteFlags.Highlight;
        var member = PartyMember;
        if (member == null)
            return;

        var inventoryManager = Resolve<IInventoryManager>();
        var tf = Resolve<ITextFormatter>();

        var name = Assets.LoadCharacterName(member.Apparent);
        IText text;
        switch (inventoryManager.ItemInHand.Item.Type)
        {
            case AssetType.Item:
            {
                if (inventoryManager.IsBackpackFull(new InventoryId(member.Id)))
                {
                    text = tf.Format(Base.SystemText.PartyPortrait_XHasNoSpaceLeft, name);
                    break;
                }

                // Give %s to %s
                var item = Assets.LoadItem(inventoryManager.ItemInHand.Item);
                text = tf.Format(
                    Base.SystemText.PartyPortrait_GiveXToX,
                    Assets.LoadStringSafe(item.Name),
                    name);
                break;
            }
            case AssetType.Gold:
                // Give gold to %s
                text = tf.Format(member.Effective.Inventory.Gold.Amount < short.MaxValue
                    ? Base.SystemText.PartyPortrait_GiveGoldToX
                    : Base.SystemText.PartyPortrait_XCannotCarryThatMuchGold, name);
                break;
            case AssetType.Rations:
                // Give food to %s
                text = tf.Format(member.Effective.Inventory.Rations.Amount < short.MaxValue
                    ? Base.SystemText.PartyPortrait_GiveFoodToX
                    : Base.SystemText.PartyPortrait_XCannotCarryThatManyRations, name);
                break;
            default:
                // %s (LP:%d, SP:%d)
                text = tf.Format(
                    Base.SystemText.PartyPortrait_XLifeMana,
                    name,
                    member.Apparent.Combat.LifePoints.Current,
                    member.Apparent.Magic.SpellPoints.Current);
                break;
        }

        Raise(new HoverTextEvent(text));
    }
}
