using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Magic;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

// Spells, magic items, and the two events of a round that nobody causes: traps, and effects that wear off
public partial class Battle
{
    const int RoundsOfFrost = 3;
    const int RoundsOfOtherEffects = 10;
    const int HoursOfShield = 10;
    const int ShieldAgainstBlows = 1, ShieldAgainstMagic = 2; // Numbers of the spells that last for hours
    SpellId _lastSpellOfTheRound;

    /// <summary>Everybody can see the life points of the monsters</summary>
    public bool IsLifeVisible { get; private set; }

    // Scripts can prevent party members from casting, see EventAction. It doesn't matter whether a thing helps them.
    async AlbionTask PerformMagic(Combatant caster)
    {
        AlbionTask Deed() => caster.Order.Action == CombatAction.UseItem ? UseItem(caster) : Cast(caster);
        var spell = Assets.LoadSpell(caster.Order.Spell);
        if (!caster.IsParty || spell == null)
        {
            await Deed();
            return;
        }

        await Resolve<IEventActionManager>().Perform(EventAction.ForSpell(ActionType.CombatSpell, spell, caster.MemberId, async () =>
        {
            await Deed();
            return true;
        }));
    }

    async AlbionTask Cast(Combatant caster)
    {
        var order = caster.Order;
        var spell = Assets.LoadSpell(order.Spell);
        if (spell == null)
            return;

        // A member of the party has to be able to afford it. A monster gives what it has and stays there without any
        // life points: only the next one who hurts it defeats it.
        int points = SpellPoints(caster);
        int price = MagicRules.PriceInLife(spell.Cost, points, caster.Sheet.Attributes?.Stamina?.Current ?? 0);
        if (caster.IsParty && price > LifePoints(caster))
        {
            Info($"[Combat] {caster.Participant.SheetId} can't afford {order.Spell}");
            caster.Order = CombatOrder.None;
            return;
        }

        Say(Base.SystemText.Magic_XCastsX, args: [caster.Sheet, spell]);
        await Talk();
        if (!caster.IsParty)
        {
            Raise(new CombatAnimationEvent(caster.Tile, CombatAnimationId.Magic));
            await Settle();
        }

        if (price > 0 && !caster.IsParty)
            Change(caster, x => x.Combat.LifePoints.Current = (ushort)Math.Max(0, x.Combat.LifePoints.Current - price));
        else if (price > 0)
        {
            Raise(new PayWithLifeEvent(caster.MemberId, (ushort)Math.Clamp(price, 0, ushort.MaxValue)));
            if (LifePoints(caster) == 0) // Told at once, as the spell may wake him up again. For the scripts nobody has struck him down
                Say(Base.SystemText.Condition_XIsUnconscious, subject: caster);
            Say(Base.SystemText.Magic_XUsedLifePointsForMagic, subject: caster);
        }

        ChangeSpellPoints(caster, -Math.Min(points, spell.Cost));
        ushort skill = 0;
        caster.Sheet.Magic?.SpellStrengths?.TryGetValue(order.Spell, out skill);
        int talent = caster.Sheet.Attributes?.MagicTalent?.Current ?? 0;
        Change(caster, x => x.Magic.SpellStrengths[order.Spell] = MagicRules.Practise(skill, talent));
        await ApplySpell(caster, spell, MagicRules.Strength(skill));
    }

    /// <summary>Magic items work without spell points and always with the same strength, but use up a charge.</summary>
    async AlbionTask UseItem(Combatant user)
    {
        var order = user.Order;
        var spell = Assets.LoadSpell(order.Spell);
        if (spell == null)
            return;

        Say(Base.SystemText.Magic_XCastsXWithX, args: [user.Sheet, spell, Assets.LoadItem(order.Item)]);
        await Talk();
        if (FindThing(user) is { } slot)
            Raise(new ConsumeItemSlotChargeEvent(new InventorySlotId(new InventoryId(user.MemberId), slot)));
        await ApplySpell(user, spell, MagicRules.ItemStrength);
    }

    /// <summary>The thing that somebody wants to use, or another one of its kind if it isn't there any more or has no charges left</summary>
    static ItemSlotId? FindThing(Combatant user)
    {
        var (order, slots) = (user.Order, user.Sheet.Inventory.Slots);
        bool canBeUsed(int x) => slots[x].Item == order.Item && slots[x].Charges > 0;
        if (order.Slot is { } chosen && canBeUsed((int)chosen))
            return chosen;

        int found = Enumerable.Range(0, slots.Count).Where(canBeUsed).DefaultIfEmpty(-1).First();
        return found < 0 ? null : (ItemSlotId)found;
    }

    /// <summary>Whom a spell hits when it is cast at a square: always only those it is meant for.</summary>
    List<Combatant> FindSpellTargets(Combatant caster, SpellData spell, int tile)
    {
        var enemies = Present.Where(x => x.IsParty != caster.IsParty);
        var friends = Present.Where(x => x.IsParty == caster.IsParty);
        var targets = spell.Targets switch
        {
            _ when SpellRule.Get(spell.Id)?.Kind == SpellKind.Blink => Present.Where(x => x.Tile == tile),
            _ when (spell.Targets & SpellTargets.AllMonsters) != 0 => enemies,
            _ when (spell.Targets & SpellTargets.RowOfMonsters) != 0 => enemies.Where(x => CombatGrid.Row(x.Tile) == CombatGrid.Row(tile)),
            _ when (spell.Targets & SpellTargets.OneMonster) != 0 => enemies.Where(x => x.Tile == tile),
            _ when (spell.Targets & SpellTargets.DeadParty) != 0 => friends, // The name is wrong, it is everybody
            _ when (spell.Targets & SpellTargets.Party) != 0 => friends.Where(x => x.Tile == tile),
            _ => []
        };

        return targets.OrderBy(x => x.Tile).ToList();
    }

    /// <summary>The wrath of the goddess chooses for itself. The stronger it is the more monsters it takes away.</summary>
    List<Combatant> ChooseVictims(int strength)
    {
        var monsters = Monsters.OrderBy(x => x.Tile).ToList();
        var chosen = new SortedSet<int>();
        int count = Math.Min(monsters.Count, MagicRules.Part(monsters.Count, strength));
        while (chosen.Count < count)
            chosen.Add(Random.Generate(monsters.Count));

        return chosen.Select(x => monsters[x]).ToList();
    }

    async AlbionTask ApplySpell(Combatant caster, SpellData spell, int strength)
    {
        var order = caster.Order;
        _lastSpellOfTheRound = order.Spell;
        if (SpellRule.Get(order.Spell) is not { } rule)
            return;

        if (rule.Kind is SpellKind.Trap or SpellKind.RemoveTrap)
        {
            await ChangeTraps(caster, rule, strength);
            return;
        }

        var targets = rule.Kind switch
        {
            SpellKind.MassDestruction => ChooseVictims(strength),
            SpellKind.ShieldForCaster or SpellKind.Withdrawal => [caster],
            _ => FindSpellTargets(caster, spell, order.Target)
        };

        if (targets.Count == 0)
        {
            if (rule.Kind == SpellKind.Healing) // Nobody says anything
                return;

            Say(Base.SystemText.Magic_XSpellDoesNotHitAnybody, caster);
            caster.Order = CombatOrder.None;
            await Talk();
            return;
        }

        TraceLog.Emit("combat_cast", ("actor", caster.Participant.SheetId), ("spell", order.Spell), ("target", order.Target), ("strength", strength));
        var show = _view.StartSpell(order.Spell, caster.Tile, strength);
        var hit = new List<int>();
        show.Begin(targets.Select(x => x.Tile).ToList());
        await Settle();
        foreach (var target in targets)
        {
            int tile = target.Tile;
            show.Approach(tile);
            await Settle();
            int left = await Defend(target, rule, strength);
            Info($"[Combat] {caster.Participant.SheetId} casts {order.Spell} at {target}: {left} of {strength} %");
            if (left <= 0)
                continue;

            hit.Add(tile);
            show.Hit(tile);
            await Until(() => show.HasStruck, LongestAnimation);
            await Affect(caster, target, order, rule, left);
            await Settle();
            await Talk();
            if (_combatEnded)
                return;
        }

        show.End(hit);
        await Settle();
    }

    /// <summary>Returns how much of the spell is left</summary>
    async AlbionTask<int> Defend(Combatant target, SpellRule rule, int strength)
    {
        bool isAttack = rule.Kind switch
        {
            SpellKind.Damage or SpellKind.Frost or SpellKind.Dazzle or SpellKind.Condition or SpellKind.Fear => rule.CanBeResisted,
            SpellKind.Destruction or SpellKind.MassDestruction or SpellKind.StealLife or SpellKind.StealMagic or SpellKind.Trap => true,
            SpellKind.Blink => true, // Even friends defend themselves
            _ => false
        };

        if (!isAttack)
            return strength;

        int kind = target.IsParty ? 0 : target.Sheet.UnknownE;
        if (!target.IsParty && ((kind & rule.Immune) != 0 || (kind & rule.Only) == 0))
        {
            Say(Base.SystemText.Magic_ThisSpellHasNoEffectOnX, args: target.Sheet);
            await Talk();
            return 0;
        }

        int resistance = target.Sheet.Attributes?.MagicResistance?.Current ?? 0;
        int left = MagicRules.StrengthAfterDefence(strength, resistance, ActiveSpell(target, ShieldAgainstMagic));
        Say(left == 0 ? Base.SystemText.Magic_XManagedToCompletelyDeflectTheSpell
            : resistance > 0 ? Base.SystemText.Magic_XManagedToPartiallyDeflectTheSpell
            : Base.SystemText.Magic_XWasNotAbleToDeflectTheSpell, args: target.Sheet);

        if (left == 0)
        {
            _view.ShowDeflection(target.Tile);
            await Settle();
        }

        await Talk();
        return left;
    }

    async AlbionTask Affect(Combatant caster, Combatant target, CombatOrder order, SpellRule rule, int strength)
    {
        switch (rule.Kind)
        {
            case SpellKind.Damage:
                Damage(target, MagicRules.Part(rule.Value, strength));
                break;

            case SpellKind.Frost:
                AddEffect(target, CombatEffect.Frozen, strength);
                await Talk();
                Damage(target, MagicRules.Part(rule.Value, strength));
                break;

            case SpellKind.Dazzle: AddEffect(target, CombatEffect.Dazzled, strength); break;
            case SpellKind.Haste: AddEffect(target, CombatEffect.Accelerated, strength); break;
            case SpellKind.Rage: AddEffect(target, CombatEffect.Berserk, strength); break;
            case SpellKind.Condition: SetCondition(target, rule.Condition ?? default); break;
            case SpellKind.Fear when target.IsParty: SetCondition(target, PlayerCondition.Panicking); break;
            case SpellKind.Fear: Change(target, x => x.Morale = (byte)Math.Max(0, x.Morale - MagicRules.LostCourage(strength))); break;

            case SpellKind.Healing when target.IsParty:
                Heal(target, MagicRules.Healing(target.Sheet.Combat.LifePoints.Max, rule.Value, strength));
                break;

            case SpellKind.Shield or SpellKind.ShieldForCaster when target.IsParty:
                foreach (int type in new[] { ShieldAgainstBlows, ShieldAgainstMagic })
                    Raise(new AddActiveSpellEvent(target.MemberId, type, (ushort)MagicRules.Part(HoursOfShield, strength), (ushort)strength));
                break;

            case SpellKind.Destruction or SpellKind.MassDestruction: Destroy(target); break;

            case SpellKind.StealLife:
            {
                // He gets all of it, even when his victim didn't have that much
                int amount = MagicRules.Part(target.Sheet.Combat.LifePoints.Max, MagicRules.Part(rule.Value, strength));
                int max = caster.Sheet.Combat.LifePoints.Max;
                Damage(target, amount);
                Change(caster, x => x.Combat.LifePoints.Current = (ushort)Math.Max(x.Combat.LifePoints.Current, Math.Min(max, x.Combat.LifePoints.Current + amount)));
                break;
            }

            case SpellKind.StealMagic:
            {
                int amount = MagicRules.Part(target.Sheet.Magic.SpellPoints.Max, MagicRules.Part(rule.Value, strength));
                amount = Math.Min(amount, SpellPoints(target));
                ChangeSpellPoints(target, -amount);
                ChangeSpellPoints(caster, amount);
                break;
            }

            case SpellKind.Blink: Blink(target, order.Destination); break;
            case SpellKind.LifeView: IsLifeVisible = true; break;

            case SpellKind.Withdrawal:
                foreach (var member in Present.Where(x => x.IsParty).ToList())
                    RunAway(member);
                break;
        }
    }

    /// <summary>From one square to another in no time. It takes the order away from the one it is done to.</summary>
    void Blink(Combatant x, int destination)
    {
        if ((Conditions(x) & (PlayerConditions.Unconscious | PlayerConditions.Paralysed)) != 0)
        {
            Say(Base.SystemText.Magic_ThisMonsterCannotBeTeleported);
            return;
        }

        if (destination < 0 || _tiles[destination] != null)
        {
            Say(Base.SystemText.Magic_TheTeleportTargetIsAlreadyOccupied);
            return;
        }

        PutOn(x, [destination], false);
        x.Order = CombatOrder.None;
    }

    /// <summary>The squares where somebody can be teleported to</summary>
    uint BlinkDestinations(Combatant x)
    {
        uint taken = Present.Aggregate(0u, (squares, y) => squares | CombatGrid.Bit(y.Tile));
        return (x.IsParty ? CombatGrid.PartyArea & ~DestinationsOfFriends(x) : CombatGrid.MonsterArea) & ~taken;
    }

    // ------------------------------------------------------------------ effects that last some rounds

    /// <summary>If he is under this effect already, only the rounds are counted anew.</summary>
    void AddEffect(Combatant x, CombatEffect effect, int strength)
    {
        int rounds = MagicRules.Rounds(effect == CombatEffect.Frozen ? RoundsOfFrost : RoundsOfOtherEffects, strength);
        if (x.Effects.ContainsKey(effect))
        {
            x.Effects[effect] = rounds;
            return;
        }

        var condition = effect switch { CombatEffect.Frozen => PlayerCondition.Paralysed, CombatEffect.Dazzled => PlayerCondition.Blind, _ => (PlayerCondition?)null };
        if (x.IsParty && condition != null && (Conditions(x) & condition.Value.ToFlag()) == 0)
            Say(ConditionText(condition.Value), subject: x);

        if (effect == CombatEffect.Berserk)
        {
            var sheet = OwnSheet(x);
            x.Rage = new RageBonus(
                sheet.Attributes.Strength.Current / 2,
                sheet.Skills.CloseCombat.Current / 2,
                sheet.Skills.RangedCombat.Current / 2,
                sheet.Skills.CriticalChance.Current / 2,
                sheet.Combat.BaseAttack / 2);
            Damage(x, LifePoints(x) / 4);
        }

        x.Effects[effect] = rounds;
        Say(EffectTexts(effect).Begin, args: x.Sheet);
    }

    void RemoveEffect(Combatant x, CombatEffect effect)
    {
        if (!x.Effects.Remove(effect))
            return;

        if (effect == CombatEffect.Berserk)
            x.Rage = RageBonus.None;

        if (!OriginalFaults)
            return;

        // The original doesn't know any more what he was like before
        switch (effect)
        {
            case CombatEffect.Frozen: ClearCondition(x, PlayerCondition.Paralysed); break;
            case CombatEffect.Dazzled: ClearCondition(x, PlayerCondition.Blind); break;
            case CombatEffect.Berserk: Change(x, LosePointsAfterRage); break;
        }
    }

    // A half more and then a third less, rounded down both times
    static void LosePointsAfterRage(CharacterSheet sheet)
    {
        static ushort Undo(int value) => (ushort)(value * 3 / 2 * 2 / 3);
        foreach (var x in new[] { sheet.Attributes.Strength, sheet.Skills.CloseCombat, sheet.Skills.RangedCombat, sheet.Skills.CriticalChance })
            x.Current = Undo(x.Current);
        sheet.Combat.BaseAttack = Undo(sheet.Combat.BaseAttack);
    }

    void RemoveEffects(Combatant x)
    {
        foreach (var effect in x.Effects.Keys.ToList())
            RemoveEffect(x, effect);
    }

    static (Base.SystemText Begin, Base.SystemText End) EffectTexts(CombatEffect effect) => effect switch
    {
        CombatEffect.Accelerated => (Base.SystemText.CombatEffect_XHasBeenMagicallyAccelerated, Base.SystemText.CombatEffect_XMagicalAccelerationIsOver),
        CombatEffect.Frozen => (Base.SystemText.CombatEffect_XIsFrozen, Base.SystemText.CombatEffect_XIsNotFrozenAnymore),
        CombatEffect.Dazzled => (Base.SystemText.CombatEffect_XHasBeenBlinded, Base.SystemText.CombatEffect_XIsNotBlindAnymore),
        _ => (Base.SystemText.CombatEffect_XHasGoneBerserk, Base.SystemText.CombatEffect_XIsNoLongerBerserk)
    };

    async AlbionTask WearOffEffects()
    {
        foreach (var x in Present.OrderBy(x => x.Tile).ToList())
        {
            foreach (var effect in x.Effects.Keys.Order().ToList())
            {
                if (--x.Effects[effect] > 0)
                    continue;

                Say(EffectTexts(effect).End, args: x.Sheet);
                RemoveEffect(x, effect);
                await Talk();
            }
        }
    }

    // ------------------------------------------------------------------ traps

    async AlbionTask ChangeTraps(Combatant caster, SpellRule rule, int strength)
    {
        var order = caster.Order;
        uint squares = SpellRule.IsForRowOfSquares(order.Spell) ? CombatGrid.RowOf(order.Target) : CombatGrid.Bit(order.Target);
        var show = _view.StartSpell(order.Spell, caster.Tile, strength);
        for (int tile = 0; tile < CombatGrid.Size; tile++)
        {
            // There is only room for one
            if (!CombatGrid.Contains(squares, tile) || _traps[tile] == null != (rule.Kind == SpellKind.Trap))
                continue;

            show.Hit(tile);
            await Until(() => show.HasStruck, LongestAnimation);
            _traps[tile] = rule.Kind == SpellKind.Trap ? new CombatTrap(order.Spell, strength, rule.Value, rule.Stays) : null;
            await Settle();
        }
    }

    /// <summary>
    /// Once per round every trap with somebody on it goes off, friend or foe. It doesn't matter whether he has
    /// just arrived or has been standing there all the time.
    /// </summary>
    async AlbionTask SpringTraps()
    {
        for (int tile = 0; tile < CombatGrid.Size; tile++)
        {
            if (_traps[tile] is not { } trap || _tiles[tile] is not { } victim)
                continue;

            Say(Base.SystemText.CombatMsg_XTriggeredATrap, victim, victim);
            await Talk();

            var show = _view.StartSpell(trap.Spell, tile, trap.Strength);
            show.GoOff(tile);
            await Until(() => show.HasStruck, LongestAnimation);
            int strength = await Defend(victim, SpellRule.Get(trap.Spell), trap.Strength);
            if (strength > 0)
                Damage(victim, MagicRules.Part(trap.Damage, strength));

            await Settle();
            if (!trap.Stays)
                _traps[tile] = null;

            await Talk();
            if (_combatEnded)
                return;
        }
    }

    // ------------------------------------------------------------------ the fallen

    async AlbionTask AnnounceFallenMembers()
    {
        while (_fallen.TryDequeue(out var member))
        {
            Say(Base.SystemText.Condition_XIsUnconscious, subject: member);
            await Talk();
            await Resolve<IEventActionManager>().Perform(new EventAction(ActionType.CombatantDies)
            {
                Actor = ActionActor.PartyMember,
                ActorId = member.MemberId,
                InCombat = true
            });

            if (_combatEnded)
                return;
        }
    }
}
