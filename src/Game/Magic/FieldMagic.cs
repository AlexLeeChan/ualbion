using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Entities.Map3D;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Magic;

/// <summary>The player chooses one of the spells that somebody knows, and whom it is for.</summary>
[Event("magic_menu", "Open the out-of-combat spell menu for a party member")]
public record ShowMagicMenuEvent([property: EventPart("member")] PartyMemberId MemberId) : EventRecord;

/// <summary>Casts a spell without asking for anything. Without a target it is for the caster.</summary>
[Event("cast_spell", "Cast a known spell outside combat")]
public record CastPartySpellEvent(
    [property: EventPart("member")] PartyMemberId MemberId,
    [property: EventPart("spell")] SpellId SpellId,
    [property: EventPart("target", true)] PartyMemberId TargetId = default) : EventRecord;

/// <summary>Uses the magic of a thing outside of a fight. The player is asked whom it is for.</summary>
public record CastPartyItemSpellEvent(PartyMemberId MemberId, InventorySlotId ItemSlot) : EventRecord;

/// <summary>Magic outside of fights</summary>
public class FieldMagic : GameComponent
{
    const int HoursUntilTired = 8;
    const int PerfectNight = 100;

    public FieldMagic()
    {
        OnAsync<ShowMagicMenuEvent>(e => ChooseSpell(e.MemberId));
        OnAsync<CastPartySpellEvent>(e => Cast(e.MemberId, e.SpellId, e.TargetId.IsNone ? e.MemberId : e.TargetId, null));
        OnAsync<CastPartyItemSpellEvent>(UseThing);
    }

    /// <summary>The place decides which spells work: town, dungeon, wilderness or house.</summary>
    public static SpellEnvironments PlaceOf(IMapData map) => (SpellEnvironments)(1 << (int)(map?.RestMode ?? RestMode.RestEightHours));
    SpellEnvironments Place => PlaceOf(TryResolve<IMapManager>()?.Current?.MapData);

    IPlayer Member(PartyMemberId id) => Resolve<IParty>().StatusBarOrder.FirstOrDefault(x => x.Id == id);

    async AlbionTask ChooseSpell(PartyMemberId id)
    {
        if (Member(id) is not { } caster)
            return;

        var choices = SpellChoice.ListFor(caster.Effective, Place, Assets.LoadSpell);
        if (choices.Count == 0)
            return;

        int choice = await RaiseQueryA(new SpellPromptEvent(choices));
        if (choice >= 0)
            await CastAtSomebody(id, choices[choice].Spell, null);
    }

    async AlbionTask UseThing(CastPartyItemSpellEvent e)
    {
        var slot = Resolve<IGameState>().GetInventory(e.ItemSlot.Id)?.GetSlot(e.ItemSlot.Slot);
        if (slot?.Item.Type == AssetType.Item && Assets.LoadSpell(Assets.LoadItem(slot.Item).Spell) is { } spell)
            await CastAtSomebody(e.MemberId, spell, e.ItemSlot);
    }

    async AlbionTask CastAtSomebody(PartyMemberId id, SpellData spell, InventorySlotId? thing)
    {
        var target = id;
        if ((spell.Targets & SpellTargets.Party) != 0)
            target = await RaiseQueryA(new PartyMemberPromptEvent(Base.SystemText.Magic_CastSpellOnWhichMember));

        if (!target.IsNone)
            await Cast(id, spell.Id, target, thing);
    }

    // The scripts are asked first: Sira needs a seed of the Triifalai for every spell.
    async AlbionTask Cast(PartyMemberId id, SpellId spellId, PartyMemberId target, InventorySlotId? thing)
    {
        if (Assets.LoadSpell(spellId) is not { } spell || SpellRule.Get(spellId) is not { } rule || Member(id) is not { } caster)
            return;

        if ((spell.Environments & Place) == 0)
        {
            Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format(Base.SystemText.SpellSelect_CannotBeCastHereAndNow)));
            return;
        }

        await Resolve<IEventActionManager>().Perform(EventAction.ForSpell(ActionType.CastSpell, spell, id, async () =>
        {
            int strength = thing == null ? Pay(caster, spell) : UseUp(thing.Value);
            if (strength > 0)
                await Apply(rule, strength, (spell.Targets & SpellTargets.DeadParty) != 0 ? Resolve<IParty>().StatusBarOrder.ToList() : [Member(target) ?? caster]);
            return true;
        }));
    }

    int UseUp(InventorySlotId thing)
    {
        Raise(new ConsumeItemSlotChargeEvent(thing));
        return MagicRules.ItemStrength;
    }

    /// <summary>It has to be paid for in any case, even if it doesn't help anybody. Returns the strength, 0 if he can't afford it.</summary>
    int Pay(IPlayer caster, SpellData spell)
    {
        var tf = Resolve<ITextFormatter>();
        int points = caster.Effective.Magic.SpellPoints.Current;
        int price = MagicRules.PriceInLife(spell.Cost, points, caster.Effective.Attributes.Stamina.Current);
        if (price > caster.Effective.Combat.LifePoints.Current)
        {
            Raise(new DescriptionTextEvent(tf.Format(Base.SystemText.SpellSelect_NotStrongEnoughToCastThisSpell)));
            return 0;
        }

        int talent = caster.Effective.Attributes.MagicTalent.Current;
        if (price > 0)
        {
            Raise(new DataChangeEvent(caster.Id, ChangeProperty.Health, NumericOperation.SubtractAmount, (ushort)price));
            Raise(new SetContextEvent(ContextType.Subject, caster.Id));
            Raise(new DescriptionTextEvent(tf.Format(Base.SystemText.Magic_XUsedLifePointsForMagic)));
        }

        Raise(new DataChangeEvent(caster.Id, ChangeProperty.Mana, NumericOperation.SubtractAmount, (ushort)Math.Min(points, (int)spell.Cost)));

        var sheet = (CharacterSheet)Resolve<IGameState>().GetSheet(caster.Id.ToSheet());
        sheet.Magic.SpellStrengths.TryGetValue(spell.Id, out var skill);
        sheet.Magic.SpellStrengths[spell.Id] = MagicRules.Practise(skill, talent);
        Raise(new InventoryChangedEvent(new InventoryId(sheet.Id)));
        return MagicRules.Strength(skill);
    }

    async AlbionTask Apply(SpellRule rule, int strength, IReadOnlyList<IPlayer> targets)
    {
        var refusal = rule.Kind switch
        {
            SpellKind.MapView when Resolve<IMapManager>().Current?.MapData.MapType is not MapType.ThreeD => Base.SystemText.Magic_ThisSpellOnlyWorksIn3DMaps,
            SpellKind.Rest when Resolve<IGameState>().HoursSinceResting <= HoursUntilTired => Base.SystemText.Magic_NobodyIsTired,
            _ => (Base.SystemText?)null
        };

        if (refusal != null)
        {
            await RaiseA(new ShowMessageEvent(refusal.Value));
            return;
        }

        Raise(new SoundEffectEvent(Base.Sample.Healing, 80, 100, 50, 0, SoundMode.GlobalOneShot));
        switch (rule.Kind)
        {
            case SpellKind.Healing:
                foreach (var x in targets)
                    Heal(x, rule, strength);
                break;

            case SpellKind.Cure:
                foreach (var x in targets)
                    Cure(x, rule.Condition ?? default);
                break;

            case SpellKind.Restoration:
                foreach (var x in targets)
                {
                    foreach (var condition in Enum.GetValues<PlayerCondition>().Where(y => (SpellRule.Restored & y.ToFlag()) != 0))
                        Cure(x, condition);
                    Heal(x, rule, strength);
                }
                break;

            case SpellKind.Rest:
                foreach (var x in targets)
                {
                    Cure(x, PlayerCondition.Exhausted);
                    Raise(new RecuperateEvent(x.Id, PerfectNight));
                }

                Raise(new ResetFatigueEvent());
                break;

            case SpellKind.Light:
                Raise(new AddAmbientLightSpellEvent((ushort)strength, (ushort)strength));
                break;

            case SpellKind.MapView:
                Raise(new RevealAutomapEvent());
                Raise(new ShowAutomapEvent());
                break;
        }
    }

    void Heal(IPlayer x, SpellRule rule, int strength)
        => Raise(new HealEvent(x.Id, (ushort)MagicRules.Healing(x.Effective.Combat.LifePoints.Max, rule.Value, strength)));

    void Cure(IPlayer x, PlayerCondition condition) => Raise(new ChangeStatusEvent(x.Id, condition, NumericOperation.SetToMinimum));
}
