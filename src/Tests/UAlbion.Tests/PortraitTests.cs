using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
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
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Status;
using UAlbion.Game.State;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The portraits at the bottom: who isn't well, who can be asked for what, and what fits into the bags</summary>
[Collection(GameDataCollection.Name)]
public class PortraitTests
{
    readonly ServicePlayer _player = new("Drirr");
    readonly StatusBarPortrait _portrait = new(1); // Drirr
    ContextMenuEvent _menu;

    public PortraitTests()
    {
        _player.Game.Exchange.Attach(_portrait);
        _player.Game.Exchange.Attach(new MenuListener(e => _menu = e));
    }

    class MenuListener : Component { public MenuListener(Action<ContextMenuEvent> action) => On(action); }

    static string Read(IText text) => string.Concat(text.GetBlocks().Select(x => x.Text));
    string Text(TextId id) => Read(_player.Game.Exchange.Resolve<ITextFormatter>().Format(id));
    List<UiSpriteElement> Pictures => ConversationPlayer.Descendants(_portrait).OfType<UiSpriteElement>().ToList();

    void Update()
    {
        _player.Game.Exchange.Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Drirr)), null);
        _player.Game.Exchange.Raise(new PostEngineUpdateEvent(), null);
    }

    [GameDataFact]
    public void EveryIllnessCanBeSeenTest()
    {
        SpriteId sick = Base.CoreGfx.CharEffect3;
        Update();
        Assert.DoesNotContain(Pictures, x => x.Id == sick && x.IsActive);
        Assert.All(Pictures, x => Assert.Null(x.Silhouette));

        foreach (var condition in Enum.GetValues<PlayerCondition>())
        {
            var conditions = (PlayerConditions)(1 << (int)condition);
            _player.Sheet("Drirr").Combat.Conditions = conditions;
            Update();
            bool isDown = conditions == PlayerConditions.Unconscious;
            Assert.Equal(!isDown, Pictures.Any(x => x.Id == sick && x.IsActive));
            Assert.Equal(isDown, Pictures.Any(x => x.Silhouette == CommonColor.BlueGrey2));
        }
    }

    [GameDataFact]
    public void MenuSaysWhyNotTest()
    {
        ContextMenuOption Find(TextId name)
        {
            _player.Game.Exchange.Raise(new InventoryChangedEvent(new InventoryId((PartyMemberId)Base.PartyMember.Drirr)), null);
            _portrait.Receive(new UiRightClickEvent(), null);
            return _menu.Options.SingleOrDefault(x => Read(x.Text) == Text(name));
        }

        TextId talk = Base.SystemText.PartyPopup_TalkTo, lead = Base.SystemText.PartyPopup_MakeLeader, look = Base.SystemText.PartyPopup_CharacterScreen;
        Assert.False(Find(lead).Disabled);
        Assert.False(Find(look).Disabled);

        void Check(PlayerConditions conditions, TextId name, TextId reason)
        {
            _player.Sheet("Drirr").Combat.Conditions = conditions;
            var option = Find(name);
            if (option == null && name == talk) // Only on a map
                return;

            Assert.Equal(!reason.IsNone, option.Disabled);
            if (!reason.IsNone)
                Assert.Equal(Text(reason), Read(((HoverTextEvent)option.Event).Source));
        }

        Check(PlayerConditions.Asleep, lead, Base.SystemText.PartyPopup_CannotLeadThePartyNow);
        Check(PlayerConditions.Asleep, look, TextId.None);
        Check(PlayerConditions.Fleeing, look, Base.SystemText.PartyPopup_ThisBackpackIsNotAvailableNow);
        Check(PlayerConditions.Poisoned, lead, TextId.None);
        Check(PlayerConditions.Insane, talk, Base.SystemText.PartyPopup_CannotTalkRightNow);
        Check(PlayerConditions.Panicking, talk, TextId.None);
    }

    [GameDataFact]
    public void FullBagsAreRefusedTest()
    {
        _player.Game.Do(new InventoryOpenEvent(Base.PartyMember.Tom));
        string Hover()
        {
            _player.Hints.Clear();
            _portrait.Receive(new HoverEvent(), null);
            return _player.Hints.Single();
        }

        string Letters(TextId id, params object[] args) => ConversationPlayer.Letters(Read(_player.Game.Exchange.Resolve<ITextFormatter>().Format(id, args)));
        var sword = _player.Give("Tom", Base.Item.Sword);
        var drirr = _player.Sheet("Drirr").Inventory;
        void PickUp(ItemSlot slot, int amount) => _player.Game.Do(new InventoryPickupEvent((ushort)amount, slot.Id.Id, slot.Id.Slot));

        PickUp(sword, 1);
        Assert.Contains(ConversationPlayer.Letters(_player.Game.Assets.LoadStringSafe(_player.Data(Base.Item.Sword).Name)), Hover(), StringComparison.Ordinal);
        foreach (var slot in drirr.BackpackSlots.Where(x => x.Item.IsNone))
            slot.Set(Base.Item.Dagger, 1);
        Update();
        Assert.Equal(Letters(Base.SystemText.PartyPortrait_XHasNoSpaceLeft, "Drirr"), Hover());
        _player.Game.Do(new InventoryReturnItemInHandEvent());

        _player.Sheet("Tom").Inventory.Gold.Set(UAlbion.Config.AssetId.Gold, 10);
        PickUp(_player.Sheet("Tom").Inventory.Gold, 5);
        Assert.Equal(Letters(Base.SystemText.PartyPortrait_GiveGoldToX, "Drirr"), Hover());
        drirr.Gold.Set(UAlbion.Config.AssetId.Gold, 32767);
        Update();
        Assert.Equal(Letters(Base.SystemText.PartyPortrait_XCannotCarryThatMuchGold, "Drirr"), Hover());
        _player.Game.Do(new InventoryReturnItemInHandEvent());

        _player.Sheet("Tom").Inventory.Rations.Set(UAlbion.Config.AssetId.Rations, 10);
        PickUp(_player.Sheet("Tom").Inventory.Rations, 5);
        drirr.Rations.Set(UAlbion.Config.AssetId.Rations, 32767);
        Update();
        Assert.Equal(Letters(Base.SystemText.PartyPortrait_XCannotCarryThatManyRations, "Drirr"), Hover());
    }
}
