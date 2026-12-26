using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.State.Player;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// Whoever falls in a fight is out of it until its end, nothing brings him back (Remove_participant). So the original doesn't let him drink either: "He is too
/// badly wounded" (Healable_member_evaluator). Ours let him, the potion was gone, and he stood nowhere
/// </summary>
[Collection(GameDataCollection.Name)]
public class HealingInFightTests
{
    static InventorySlotId Slot(int n) => new(new InventoryId((PartyMemberId)Base.PartyMember.Tom), (ItemSlotId)n);
    static ItemSlot Backpack(TestFight fight, int n) => fight.Sheet("Tom").Inventory.Slots[n];

    static ItemId Find(TestFight fight, ItemType type) => UAlbion.Config.AssetMapping.Global.EnumerateAssetsOfType(UAlbion.Config.AssetType.Item).Select(x => fight.Game.Assets.LoadItem((ItemId)x)).First(x => x?.TypeId == type).Id;

    static List<string> Hints(TestFight fight)
    {
        var hints = new List<string>();
        fight.Game.Exchange.Attach(new AdHocComponent("hints", x => x.On<HoverTextEvent>(e => hints.Add(string.Concat(e.Source?.GetBlocks().Select(y => y.Text) ?? [])))));
        return hints;
    }

    static void Drink(TestFight fight, string who)
    {
        _ = fight.Game.Exchange.RaiseA(new DrinkItemEvent(Slot(2)), null);
        var dialog = fight.Game.Windows.OfType<PartyMemberPromptDialog>().Single();
        dialog.Receive(new RespondEvent(fight.Game.Members.ToList().IndexOf(who) + 1), null);
    }

    static string Text(TestFight fight, Base.SystemText id) => string.Concat(fight.Game.Exchange.Resolve<UAlbion.Game.Text.ITextFormatter>().Format((TextId)id).GetBlocks().Select(x => x.Text));

    [GameDataFact]
    public void NoPotionForTheFallen()
    {
        var fight = new TestFight("Drirr", "Sira");
        fight.Change("Tom", x => x.Inventory.Slots[2].Set(Base.Item.GreenHealingPotion, 5));
        fight.Change("Drirr", x => (x.Combat.LifePoints.Current, x.Combat.Conditions) = (0, PlayerConditions.Unconscious));
        fight.Change("Sira", x => x.Combat.LifePoints.Current = 10);
        fight.Start((Base.MonsterSheet.Skrinn1, 8));
        var hints = Hints(fight);

        Drink(fight, "Drirr");
        Assert.Contains(Text(fight, Base.SystemText.Misc_IsTooHurtToBeHealed), hints);
        Assert.Single(fight.Game.Windows.OfType<PartyMemberPromptDialog>()); // Somebody else can still be chosen
        fight.Do(new CloseWindowEvent());
        Assert.Equal((5, 0, PlayerConditions.Unconscious), (Backpack(fight, 2).Amount, fight.LifePoints("Drirr"), fight.Conditions("Drirr")));

        Drink(fight, "Sira");
        fight.CloseTexts();
        Assert.Equal((4, 35), (Backpack(fight, 2).Amount, fight.LifePoints("Sira")));
        Assert.Equal(-1, fight.TileOf("Drirr"));
    }

    /// <summary>Outside of a fight the same potion wakes him, there as here</summary>
    [GameDataFact]
    public void AfterTheFightItHelps()
    {
        var fight = new TestFight("Drirr");
        fight.Change("Tom", x => x.Inventory.Slots[2].Set(Base.Item.GreenHealingPotion, 5));
        fight.Change("Drirr", x => (x.Combat.LifePoints.Current, x.Combat.Conditions) = (0, PlayerConditions.Unconscious));
        Drink(fight, "Drirr");
        for (int i = 0; i < 5; i++)
            fight.Do(new DismissMessageEvent());
        Assert.Equal((4, 25, (PlayerConditions)0), (Backpack(fight, 2).Amount, fight.LifePoints("Drirr"), fight.Conditions("Drirr")));
    }

    /// <summary>Maps, torches and scrolls have to wait until the fight is over. Magic things are used from the squares of the fight, that is an order (Inventory_item_PUM_evaluator)</summary>
    [GameDataFact]
    public void OnlyDrinkingInAFight()
    {
        var fight = new TestFight("Drirr");
        ItemId scroll = Find(fight, ItemType.SpellScroll), map = Find(fight, ItemType.Document);
        ItemId[] things = [Base.Item.GreenHealingPotion, Base.Item.Torch, map, scroll];
        fight.Change("Tom", x => { for (int i = 0; i < things.Length; i++) x.Inventory.Slots[2 + i].Set(things[i], 2); });
        var manager = fight.Game.Exchange.Resolve<IInventoryManager>();
        TextId[] Refusals() => [.. Enumerable.Range(2, things.Length).Select(x => manager.WhyNotUse(Slot(x)))];
        Assert.All(Refusals(), x => Assert.True(x.IsNone));

        fight.Start((Base.MonsterSheet.Skrinn1, 8));
        TextId no = Base.SystemText.InvPopup_NotDuringCombat;
        Assert.Equal([TextId.None, no, no, no], Refusals());
        for (int i = 1; i < things.Length; i++)
        {
            foreach (IEvent e in new IEvent[] { new UseItemEvent(Slot(2 + i)), new ReadItemEvent(Slot(2 + i)), new ReadSpellScrollEvent(Slot(2 + i)) })
                fight.Do(e);
            Assert.Equal((things[i], 2), (Backpack(fight, 2 + i).Item, Backpack(fight, 2 + i).Amount));
        }

        Assert.Null(fight.OpenText);
        fight.Change("Tom", x => x.Inventory.Slots[2].Flags |= ItemSlotFlags.Broken);
        Assert.Equal((TextId)Base.SystemText.InvMsg_ItemIsBroken, manager.WhyNotUse(Slot(2)));
    }
}
