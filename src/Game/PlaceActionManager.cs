using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game;

/// <summary>
/// The things one can buy in conversations and at certain places: training, healing, cures, a bed for the night, food,
/// spells, repairs and so on, and the way to the merchants.
///
/// Most of them go like this: the player chooses what he wants, is told the price, and agrees. Every service has its
/// usual texts, but an event can bring its own. The event only counts as successful when something was bought, as many
/// chains ask for that afterwards.
///
/// Trainers and those who examine, repair or recharge things only deal with the leader and what he carries.
/// </summary>
public class PlaceActionManager : GameServiceComponent<IPlaceActionManager>, IPlaceActionManager
{
    /// <summary>One visit</summary>
    record Service(PlaceActionEvent Event, StringSetId Texts)
    {
        public int Price => Event.Price;
        public int Value => Event.Value;
        public StringId? Text(byte number) =>
            number == PlaceActionEvent.StandardText || Texts.IsNone ? null : new StringId(Texts, number);

        public StringId Text(byte number, TextId standard) => Text(number) ?? new StringId(standard);
    }

    public int LastPrice { get; private set; }

    public PlaceActionManager() => OnAsync<PlaceActionEvent>(OnPlaceAction);

    IParty Party => Resolve<IParty>();
    PartyMemberId Leader => Party.Leader.Id;
    ICharacterSheet Sheet(PartyMemberId id) => Resolve<IGameState>().GetSheet(id.ToSheet());
    bool HasOriginalFaults => ReadVar(V.User.Gameplay.OriginalFaults);

    async AlbionTask OnPlaceAction(PlaceActionEvent e)
    {
        var context = Context as EventContext;
        var service = new Service(e, context?.EventSet?.StringSetId ?? StringSetId.None);
        SetSubject(Leader);

        bool success = await (e.Type switch
        {
            PlaceActionType.LearnCloseCombat => Train(service),
            PlaceActionType.Heal => Heal(service),
            PlaceActionType.Cure => Cure(service),
            PlaceActionType.RemoveCurse => RemoveCurse(service),
            PlaceActionType.AskOpinion => Examine(service),
            PlaceActionType.RestoreItemEnergy => Recharge(service),
            PlaceActionType.SleepInRoom => Sleep(service),
            PlaceActionType.Merchant => Trade(service),
            PlaceActionType.ScrollMerchant => Trade(service),
            PlaceActionType.OrderFood => BuyFood(service),
            PlaceActionType.LearnSpells => LearnSpell(service),
            PlaceActionType.RepairItem => Repair(service),
            _ => AlbionTask.FromResult(false) // The original has a number for journeys, but nobody sells any
        });

        if (context != null) // The deeds change it too
            context.LastEventResult = success;
    }

    // ------------------------------------------------------------------ talking and paying

    void SetSubject(PartyMemberId id) => Raise(new SetContextEvent(ContextType.Subject, id));
    AlbionTask Say(TextId text) => RaiseA(new ShowMessageEvent(text));
    async AlbionTask<bool> Refuse(TextId text)
    {
        await Say(text);
        return false;
    }

    AlbionTask SayAfterwards(Service service, TextId standard)
    {
        var own = service.Text(service.Event.ActionText);
        return own is { } id ? RaiseA(new ShowMessageEvent(Resolve<ITextFormatter>().Format(id))) : Say(standard);
    }

    public async AlbionTask<bool> AskAndPay(int price, StringId? question)
    {
        if (price == 0)
            return true;

        LastPrice = price;
        if (price > Party.TotalGold)
            return await Refuse(Base.SystemText.Shop_ThePartyDoesNotHaveEnoughGold);

        var tf = Resolve<ITextFormatter>();
        var prompt = question is { } id
            ? new YesNoPromptEvent(id)
            : new YesNoPromptEvent(Base.SystemText.Shop_ThatllBeNNCoinsDoYouWantToBuyIt)
                { Text = tf.Format(Base.SystemText.Shop_ThatllBeNNCoinsDoYouWantToBuyIt, price / 10, price % 10) };

        if (!await RaiseQueryA(prompt))
            return false;

        Raise(new SharePartyGoldEvent(-price));
        return true;
    }

    AlbionTask<bool> AskAndPay(Service service, int price) => AskAndPay(price, service.Text(service.Event.BuyText));

    /// <summary>Returns 0 if the player changed his mind, or null if he can't even pay for one</summary>
    async AlbionTask<int?> AskHowMany(int wanted, int price, StringId question)
    {
        int max = ServiceRules.Affordable(wanted, price, Party.TotalGold);
        if (max > 0)
            return await RaiseQueryA(new NumericPromptEvent(question, 0, max) { Start = 1 });

        await Say(Base.SystemText.Shop_ThePartyDoesNotHaveEnoughGold);
        return null;
    }

    /// <summary>
    /// Ask which of the party is meant. Those who don't need it are shown, but can't be chosen. Returns none if the
    /// player changed his mind, or if there is nobody.
    /// </summary>
    async AlbionTask<PartyMemberId> AskWho(
        Func<IPlayer, bool> needsIt,
        StringId question,
        TextId refusal,
        TextId nobody)
    {
        var refusals = Party.StatusBarOrder.Where(x => !needsIt(x)).ToDictionary(x => x.Id, _ => refusal);
        if (refusals.Count == Party.StatusBarOrder.Count)
        {
            await Say(nobody);
            return PartyMemberId.None;
        }

        var id = await RaiseQueryA(new PartyMemberPromptEvent(question) { Refusals = refusals });
        if (!id.IsNone)
            SetSubject(id);
        return id;
    }

    // ------------------------------------------------------------------ people

    async AlbionTask<bool> Train(Service service)
    {
        var id = Leader;
        var skill = (Skill)service.Value;
        var sheet = Sheet(id);
        var value = sheet.Skills.GetSkill(skill);
        int points = sheet.Combat.TrainingPoints;
        if (points == 0)
            return await Refuse(Base.SystemText.Shop_ThereAreNoTrainingPointsLeft);

        // While he is exhausted the real value is kept behind the current one
        int current = !HasOriginalFaults && value.Backup > 0 ? value.Backup : value.Current;
        if (current >= value.Max)
            return await Refuse(Base.SystemText.Shop_ThereIsNothingICanTeachYouNow);

        var question = service.Text(service.Event.SelectorText, Base.SystemText.Shop_ByHowManyPointsDoYouWantToImproveYourSkill);
        int amount = await AskHowMany(Math.Min(value.Max - current, points), service.Price, question) ?? 0;
        if (amount == 0 || !await AskAndPay(service, amount * service.Price))
            return false;

        Raise(new ChangeSkillEvent(id, skill, NumericOperation.AddAmount, (ushort)amount));
        Raise(new DataChangeEvent(id, ChangeProperty.TrainingPoints, NumericOperation.SubtractAmount, (ushort)amount));
        await SayAfterwards(service, Base.SystemText.Shop_LeaderTakesIntensiveTraining);
        return true;
    }

    static int MissingLife(IPlayer player) => player.Effective.Combat.LifePoints.Max - player.Effective.Combat.LifePoints.Current;
    async AlbionTask<bool> Heal(Service service)
    {
        var id = await AskWho(
            x => MissingLife(x) > 0,
            service.Text(service.Event.SelectorText, Base.SystemText.Shop_WhoDoYouWantMeToHeal),
            Base.SystemText.Shop_ThisPersonDoesntNeedHealing,
            Base.SystemText.Shop_NoOneInThisPartyNeedsHealing);

        if (id.IsNone)
            return false;

        var question = new StringId((TextId)Base.SystemText.Shop_HowManyLifePointsDoYouWantMeToHeal);
        int amount = await AskHowMany(MissingLife(Party[id]), service.Price, question) ?? 0;
        if (amount == 0 || !await AskAndPay(service, amount * service.Price))
            return false;

        Raise(new DataChangeEvent(id, ChangeProperty.Health, NumericOperation.AddAmount, (ushort)amount));
        await SayAfterwards(service, Base.SystemText.Shop_XsLifePointsHaveBeenRestored);
        return true;
    }

    async AlbionTask<bool> Cure(Service service)
    {
        // The original offers to heal people who are only exhausted or paralysed, but then has nothing to offer.
        PlayerConditions Conditions(IPlayer x) => Sheet(x.Id).Combat.Conditions;
        bool NeedsIt(IPlayer x) => HasOriginalFaults
            ? Conditions(x) != 0
            : ServiceRules.CurableConditions(Conditions(x)).Any();

        var id = await AskWho(
            NeedsIt,
            service.Text(service.Event.SelectorText, Base.SystemText.Shop_WhoDoYouWantMeToHeal),
            Base.SystemText.Shop_ThisPersonDoesntNeedHealing,
            Base.SystemText.Shop_NoOneInThisPartyNeedsHealing);

        if (id.IsNone)
            return false;

        var conditions = ServiceRules.CurableConditions(Conditions(Party[id])).ToArray();
        var tf = Resolve<ITextFormatter>();
        var options = conditions
            .Select(x => new ListPromptOption(tf.Format((Base.SystemText)((int)Base.SystemText.Condition_Unconscious + (int)x))))
            .ToArray();

        int choice = await AskWhich(Base.SystemText.Shop_HealWhichCondition, options);
        if (choice < 0 || !await AskAndPay(service, ServiceRules.CurePrice(conditions[choice], service.Price)))
            return false;

        Raise(new ChangeStatusEvent(id, conditions[choice], NumericOperation.SetToMinimum));
        await SayAfterwards(service, Base.SystemText.Shop_XIsHealed);
        return true;
    }

    async AlbionTask<bool> RemoveCurse(Service service)
    {
        var id = await AskWho(
            x => x.Effective.Inventory.EnumerateBodyParts().Any(IsCursed),
            new StringId((TextId)Base.SystemText.Shop_WhoseCursedItemsDoYouWantMeToRemove),
            Base.SystemText.Shop_ThisPersonDoesNotCarryAnyCursedItems,
            Base.SystemText.Shop_NoneOfYouCarriesAnyCursedItems);

        if (id.IsNone || !await AskAndPay(service, service.Price))
            return false;

        Raise(new DestroyCursedEquipmentEvent(id));
        await SayAfterwards(service, Base.SystemText.Shop_XsCursedItemsHaveBeenRemoved);
        return true;
    }

    static bool IsCursed(IReadOnlyItemSlot slot) => slot.Item.Type == AssetType.Item && (slot.Flags & ItemSlotFlags.Cursed) != 0;

    async AlbionTask<int> AskWhich(TextId question, ListPromptOption[] options) =>
        options.Length == 0 ? -1 : await RaiseQueryA(new ListPromptEvent(question, options));

    async AlbionTask<bool> LearnSpell(Service service)
    {
        // As in the original the last one who knows the school. There is never more than one in the game.
        var school = (SpellClass)service.Value;
        var player = Party.StatusBarOrder.LastOrDefault(x =>
            (Sheet(x.Id).Combat.Conditions & PlayerConditions.Unconscious) == 0
            && (Sheet(x.Id).Magic.SpellClasses & school.ToFlag()) != 0);

        if (player == null)
            return await Refuse(Base.SystemText.Shop_NoOneInYourPartyCanLearnMyKindOfMagic);

        SetSubject(player.Id);
        var sheet = Sheet(player.Id);
        var spells = GetSpells(school).ToArray();
        var options = spells
            .Select(x => new ListPromptOption(new LiteralText($"{Assets.LoadStringSafe(x.Name)} ({x.LevelRequirement})"))
            {
                Refusal = sheet.Magic.KnownSpells.Contains(x.Id) ? Base.SystemText.InvMsg_ThisSpellIsAlreadyKnown
                    : x.LevelRequirement > sheet.Level ? Base.SystemText.InvMsg_ThisSpellsLevelIsTooHigh
                    : TextId.None
            })
            .ToArray();

        int choice = await AskWhich(Base.SystemText.Shop_LearnWhichSpell, options);
        if (choice < 0 || !await AskAndPay(service, service.Price * spells[choice].LevelRequirement))
            return false;

        Raise(new LearnSpellEvent(player.Id.ToSheet(), spells[choice].Id));
        await SayAfterwards(service, Base.SystemText.InvMsg_XLearnedTheSpell);
        return true;
    }

    const int SpellsPerSchool = 30;
    IEnumerable<SpellData> GetSpells(SpellClass school)
    {
        var manager = Resolve<ISpellManager>();
        for (byte i = 0; i < SpellsPerSchool; i++)
            if (ServiceRules.IsRealSpell(school, i) && manager.GetSpellOrDefault(manager.GetSpellId(school, i)) is { } spell)
                yield return spell;
    }

    // ------------------------------------------------------------------ the whole party

    async AlbionTask<bool> Sleep(Service service)
    {
        // Those who are unconscious are carried up for free
        int living = Party.StatusBarOrder.Count(x => (Sheet(x.Id).Combat.Conditions & PlayerConditions.Unconscious) == 0);
        if (living == 0 || !await AskAndPay(service, living * service.Price))
            return false;

        await SayAfterwards(service, Base.SystemText.Shop_LeaderAndHisCompanionsAreLedToTheirRoomsWhereTheySpendAPeacefulNight);
        await RaiseA(new SleepAtInnEvent(service.Value));
        return true;
    }

    async AlbionTask<bool> BuyFood(Service service)
    {
        var question = service.Text(service.Event.SelectorText, Base.SystemText.Shop_HowManyRationsDoYouWantToBuy);
        int amount = await AskHowMany(ServiceRules.MaxCarried, service.Price, question) ?? 0;
        if (amount == 0 || !await AskAndPay(service, amount * service.Price))
            return false;

        Raise(new SharePartyFoodEvent(amount));
        await SayAfterwards(service, Base.SystemText.Shop_TheRationsHaveBeenBought);
        return true;
    }

    bool _hasBought;
    public void OnBought() => _hasBought = true;
    async AlbionTask<bool> Trade(Service service)
    {
        var e = service.Event;
        _hasBought = false;
        await RaiseA(new MerchantEvent(new MerchantId(AssetType.Merchant, e.MerchantNumber), PartyMemberId.None, e.Price)
        {
            OnlySells = e.Type == PlaceActionType.ScrollMerchant,
            GreetingText = service.Text(e.SelectorText),
            BuyText = service.Text(e.BuyText),
            BoughtText = service.Text(e.ActionText)
        });
        return _hasBought;
    }

    // ------------------------------------------------------------------ things

    /// <summary>Let the player choose one of the leader's things. Returns null if he doesn't want to.</summary>
    async AlbionTask<(ItemPromptOption Slot, ItemData Item)?> AskForItem(
        Service service,
        TextId question,
        Func<IReadOnlyItemSlot, ItemData, TextId> getRefusal)
    {
        var inventory = Party.Leader.Effective.Inventory;
        var options = Enumerable.Range(0, inventory.Slots.Count)
            .Select(x => (Id: (ItemSlotId)x, Slot: inventory.Slots[x]))
            .Where(x => x.Slot.Item.Type == AssetType.Item)
            .OrderBy(x => x.Id.IsBodyPart() ? 0 : 1)
            .Select(x => new ItemPromptOption(x.Id, x.Slot, getRefusal(x.Slot, Assets.LoadItem(x.Slot.Item))))
            .ToArray();

        int choice = await RaiseQueryA(new ItemPromptEvent(service.Text(service.Event.SelectorText, question), options));
        return choice < 0 ? null : (options[choice], Assets.LoadItem(options[choice].Slot.Item));
    }

    async AlbionTask<bool> Examine(Service service)
    {
        var id = Leader;
        var choice = await AskForItem(service, Base.SystemText.Shop_WhichItemDoYouWantMeToExamine, (slot, _) =>
            (slot.Flags & ItemSlotFlags.ExtraInfo) != 0 ? Base.SystemText.Shop_ThisItemHasAlreadyBeenExamined : TextId.None);

        if (choice is not var (slot, item) || !await AskAndPay(service, ServiceRules.ItemServicePrice(item.Value, service.Price)))
            return false;

        Raise(new IdentifyInventorySlotEvent(id, slot.Id));
        await SayAfterwards(service, Base.SystemText.Shop_TheItemHasBeenExaminedInformationIsNowAvailable);
        return true;
    }

    async AlbionTask<bool> Repair(Service service)
    {
        var id = Leader;
        var choice = await AskForItem(service, Base.SystemText.Shop_RepairWhichItem, (slot, _) =>
            (slot.Flags & ItemSlotFlags.Broken) == 0 ? Base.SystemText.Shop_ThisItemIsNotBroken : TextId.None);

        if (choice is not var (slot, item) || !await AskAndPay(service, ServiceRules.ItemServicePrice(item.Value, service.Price)))
            return false;

        Raise(new RepairInventorySlotEvent(id, slot.Id));
        await SayAfterwards(service, Base.SystemText.Shop_TheItemHasBeenRepaired);
        return true;
    }

    async AlbionTask<bool> Recharge(Service service)
    {
        var id = Leader;
        var choice = await AskForItem(service, Base.SystemText.Shop_WhichItemDoYouWantToBeRecharged, (slot, item) =>
            item.Spell.IsNone ? Base.SystemText.Magic_ThisIsNotAMagicalItem
            : slot.Charges >= item.MaxCharges ? Base.SystemText.Shop_ThisItemIsAlreadyFullyCharged
            : slot.Enchantment >= item.MaxEnchantmentCount ? Base.SystemText.Shop_ThisItemCannotBeRechargedAnymore
            : TextId.None);

        if (choice is not var (slot, item))
            return false;

        var question = new StringId((TextId)Base.SystemText.Shop_RestoreHowManyCharges);
        int amount = await AskHowMany(item.MaxCharges - slot.Slot.Charges, service.Price, question) ?? 0;
        if (amount == 0 || !await AskAndPay(service, amount * service.Price))
            return false;

        Raise(new RechargeInventorySlotEvent(id, slot.Id, (ushort)amount));
        await SayAfterwards(service, Base.SystemText.Shop_ThisItemHasBeenChargedWithMagicalEnergy);
        return true;
    }
}
