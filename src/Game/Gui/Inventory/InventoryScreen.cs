using System;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State.Player;

namespace UAlbion.Game.Gui.Inventory;

public class InventoryScreen : Dialog
{
    public InventoryScreen(
        IEvent modeEvent,
        PartyMemberId activeCharacter,
        Func<InventoryPage> getPage,
        bool isLocked,
        IInventory leftBehind = null) : base(DialogPositioning.TopLeft, -1) // Below every text, also below one that is opened together with it
    {
        ArgumentNullException.ThrowIfNull(modeEvent);
        ArgumentNullException.ThrowIfNull(getPage);

        On<UiRightClickEvent>(e => e.Propagating = !Resolve<IInventoryManager>().PutItemInHandBack());

        var leftPane =
            modeEvent switch
            {
                InventoryOpenEvent _ => new InventoryCharacterPane(activeCharacter, getPage),
                MerchantEvent me => new InventoryMerchantPane(me.MerchantId),
                ChestEvent ce => isLocked ? (IUiElement)new InventoryLockPane(ce) : new InventoryChestPane(ce.ChestId, ce.IsJunkPile),
                ILeftBehindEvent => new InventoryLeftBehindPane(leftBehind),
                DoorEvent de => new InventoryLockPane(de),
                _ => throw new InvalidOperationException($"Unexpected inventory mode event {modeEvent}")
            };

        var middlePane = new InventoryMidPane(activeCharacter);
        var rightPane = new InventoryRightPane(activeCharacter, modeEvent is MerchantEvent, modeEvent is ShowBattleLootEvent ? Base.SystemText.Combat_ExitCombatScreen : Base.SystemText.Misc_ExitScreen);

        // var frameDivider = new FrameDivider(135, 0, 4, 192);

        AttachChild(new UiFixedPositionElement(Base.UiBackground.Slab, UiConstants.UiExtents, Api.Visual.DrawLayer.Interface, goesOn: true));
        AttachChild(new FixedPosition(new Rectangle(0, 0, 135, UiConstants.ActiveAreaExtents.Height), leftPane));
        AttachChild(new FixedPosition(new Rectangle(142, 0, 134, UiConstants.ActiveAreaExtents.Height), middlePane));
        AttachChild(new FixedPosition(new Rectangle(280, 0, 71, UiConstants.ActiveAreaExtents.Height), rightPane));
    }
}