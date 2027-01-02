using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Game.Events;

namespace UAlbion.Game.Combat;

// What somebody does in his turn, except for magic
public partial class Battle
{
    // ------------------------------------------------------------------ walking

    /// <summary>
    /// A member of the party only needs his destination to be free. A monster goes square by square and stops in front
    /// of the first one that somebody else has taken in the meantime.
    /// </summary>
    async AlbionTask Walk(Combatant x)
    {
        var path = x.Order.Path;
        x.Order = CombatOrder.None;
        Say(Base.SystemText.CombatMsg_XIsMoving, x);

        if (x.IsParty)
            path = _tiles[path[^1]] == null ? [path[^1]] : [];
        else
            path = path.TakeWhile(tile => _tiles[tile] == null).ToList();

        if (path.Count > 0)
            PutOn(x, path);
        else if (x.IsParty)
            Say(Base.SystemText.CombatMsg_MoveWasBlocked);

        await Talk();
    }

    void PutOn(Combatant x, IReadOnlyList<int> path, bool isWalking = true)
    {
        int from = x.Tile;
        _tiles[from] = null;
        x.Tile = path[^1];
        _tiles[x.Tile] = x;
        Info($"[Combat] {x.Participant.SheetId} moves from tile {from} to {x.Tile}");
        TraceLog.Emit("combat_move", ("actor", x.Participant.SheetId), ("from", from), ("to", x.Tile));
        Raise<IEvent>(isWalking ? new CombatWalkEvent(from, path) : new CombatBlinkEvent(from, x.Tile));
    }

    async AlbionTask Flee(Combatant x)
    {
        int lastRow = x.IsParty ? CombatGrid.LastRow : 0;
        if (CombatGrid.Row(x.Tile) != lastRow)
            return;

        Say(Base.SystemText.CombatMsg_XIsFleeing, x);
        await Talk();
        RunAway(x);
        await Settle();
    }

    void RunAway(Combatant x)
    {
        if (x.IsParty)
            Raise(new Formats.MapEvents.ChangeStatusEvent(Target(x), PlayerCondition.Fleeing, Formats.MapEvents.NumericOperation.AddAmount, 1));
        else
            _experience += x.Sheet.ExperienceReward; // It counts as defeated, but takes its things along

        Info($"[Combat] {x.Participant.SheetId} fled the battle");
        TraceLog.Emit("combat_fled", ("actor", x.Participant.SheetId));
        int tile = x.Tile;
        Leave(x);
        Raise(new CombatFleeEvent(tile));
    }

    // ------------------------------------------------------------------ fighting

    /// <summary>Strike or shoot as often as possible. When there is no point in going on the order is over as well.</summary>
    async AlbionTask Attack(Combatant attacker, bool isRanged)
    {
        int strikes = attacker.Sheet.Combat.ActionPoints;
        if (attacker.Effects.ContainsKey(CombatEffect.Accelerated))
            strikes *= 2;

        for (int i = 0; i < strikes; i++)
        {
            bool goOn = isRanged ? await Shoot(attacker) : await Strike(attacker);
            await Talk();
            if (_combatEnded || attacker.IsGone)
                return;

            if (goOn)
                continue;

            attacker.Order = CombatOrder.None;
            return;
        }
    }


    async AlbionTask<bool> Strike(Combatant attacker)
    {
        if (attacker.IsParty)
            Raise(new CombatBlowEvent(attacker.Order.Target));
        else
            Raise(new CombatAnimationEvent(attacker.Tile, CombatAnimationId.Melee));
        await Settle();

        return await Hit(attacker, _tiles[attacker.Order.Target], HeldWeapon(attacker, ItemType.CloseRangeWeapon), Skill.Melee);
    }

    ItemData HeldWeapon(Combatant x, ItemType type)
        => x.Sheet.Inventory?.RightHand is { Item.IsNone: false } slot && Assets.LoadItem(slot.Item) is { } item && item.TypeId == type ? item : null;

    async AlbionTask<bool> Shoot(Combatant attacker)
    {
        var weapon = HeldWeapon(attacker, ItemType.LongRangeWeapon); // The shot may be the weapon itself
        var (projectile, usedUp) = CombatEquipment.FindProjectile(attacker.Sheet.Inventory, Assets.LoadItem);
        if (!attacker.IsParty)
            Raise(new CombatAnimationEvent(attacker.Tile, CombatAnimationId.Ranged));
        Raise(new CombatShotEvent(attacker.Tile, attacker.Order.Target, projectile?.AmmoAnim ?? 0));
        await Settle();

        // It is gone, no matter whether it hits
        bool isLast = false;
        if (usedUp != ItemSlotId.None)
        {
            isLast = CombatEquipment.IsLast(attacker.Sheet.Inventory, usedUp);
            UseUp(attacker, usedUp);
            if (isLast)
                Say(Base.SystemText.CombatMsg_XHasUsedUpHisAmmunition, attacker);
        }

        bool goOn = await Hit(attacker, _tiles[attacker.Order.Target], weapon, Skill.Ranged);
        return goOn && !isLast;
    }

    /// <summary>Works out what a strike does. Returns whether it makes sense to strike once more.</summary>
    async AlbionTask<bool> Hit(Combatant attacker, Combatant victim, ItemData weapon, Skill skill)
    {
        if (victim == null)
        {
            Say(Base.SystemText.CombatMsg_XMisses, attacker);
            return false;
        }

        if (weapon != null)
            Say(Base.SystemText.CombatMsg_XIsAttackingXWithX, attacker, victim, weapon);
        else
            Say(Base.SystemText.CombatMsg_XAttacksX, attacker, victim);

        if (!Random.Probe(SkillOf(attacker, skill), 100))
        {
            Say(Base.SystemText.CombatMsg_XMissesHisVictim, attacker, victim);
            return true;
        }

        await Talk();
        bool goOn = !await TryToBreak(attacker, ItemSlotId.RightHand);
        await TryToBreak(victim, ItemSlotId.Chest);
        await TryToBreak(victim, ItemSlotId.Head);

        int damage;
        if (!IsEndMonster(victim) && Random.Probe(SkillOf(attacker, Skill.CriticalChance), 100))
        {
            Say(Base.SystemText.CombatMsg_XMakesCriticalHit, attacker, victim);
            await Talk();
            damage = LifePoints(victim);
        }
        else
            damage = RollDamage(attacker, victim);

        if (damage <= 0)
        {
            Say(Base.SystemText.CombatMsg_NoDamageDone, attacker, victim);
            return goOn;
        }

        bool isProtected = IsProtected(victim); // God mode takes this blow away
        Damage(victim, damage);
        await Settle();
        if (!attacker.IsParty)
            SpecialAttack(attacker, victim, isProtected);

        return goOn && !victim.IsGone;
    }

    int RollDamage(Combatant attacker, Combatant victim)
    {
        int strength = (attacker.Sheet.Attributes?.Strength?.Current ?? 0) + attacker.Rage.Strength;

        int damage = BaseDamage(attacker) + strength / 25;
        int protection = DamageCalculator.TotalDefense(victim.Sheet.Combat);
        damage += damage * ActiveSpell(attacker, 0) / 100;
        damage = DamageCalculator.VaryDamage(damage, Random.Generate(51));
        protection += protection * ActiveSpell(victim, ShieldAgainstBlows) / 100;
        protection = DamageCalculator.VaryDamage(protection, Random.Generate(51));
        return damage - protection;
    }

    /// <summary>
    /// With every hit the weapon, the armour and the helmet may break. A broken thing is taken off and lies with
    /// the loot after the fight, no matter whose it was.
    /// </summary>
    async AlbionTask<bool> TryToBreak(Combatant owner, ItemSlotId slotId)
    {
        var slot = owner.Sheet.Inventory?.GetSlot(slotId);
        if (slot == null || slot.Item.IsNone || (slot.Flags & ItemSlotFlags.Broken) != 0)
            return false;

        var item = Assets.LoadItem(slot.Item);
        if (item == null || !Random.Probe(item.BreakRate, 1000))
            return false;

        Info($"[Combat] {owner.Participant.SheetId}'s {item.Id} broke (rate {item.BreakRate}/1000)");
        TraceLog.Emit("item_broke", ("owner", owner.Participant.SheetId), ("item", item.Id), ("slot", slotId));
        LeaveBehind(new ItemSlot(default).Set(slot.Item, 1, slot.Flags | ItemSlotFlags.Broken, slot.Charges, slot.Enchantment));
        if (owner.IsParty)
            Raise(new BreakInventorySlotEvent(owner.MemberId, slotId));
        else
            Change(owner, x => CombatEquipment.TakeOne(x.Inventory.GetSlot(slotId)));

        await ShowWindow(Base.SystemText.CombatMsg_XIsBroken, item);
        return true;
    }

    const int ChanceOfSpecialAttack = 10;

    /// <summary>What some monsters do to their victims on top of the damage</summary>
    void SpecialAttack(Combatant monster, Combatant victim, bool isProtected)
    {
        PlayerCondition[] effects = monster.Sheet.UnkownC switch
        {
            4 => [PlayerCondition.Panicking], // Warniak 1 to 3
            5 => [PlayerCondition.Panicking, PlayerCondition.Poisoned],
            6 => [PlayerCondition.Ill, PlayerCondition.Insane, PlayerCondition.Poisoned],
            _ => []
        };

        if (effects.Length > 0 && Random.Probe(ChanceOfSpecialAttack, 100))
            SetCondition(victim, effects[effects.Length == 1 ? 0 : Random.Generate(effects.Length)]);

        // The last enemy can't be beaten, it gives up when only a few are left standing (see CombatFormulas). With god mode nobody ever falls, so the first blow has to do
        if (monster.Sheet.UnkownC == AiTactic)
        {
            var members = Resolve<State.IParty>().StatusBarOrder;
            int conscious = members.Count(x => (x.Effective.Combat.Conditions & PlayerConditions.Unconscious) == 0);
            _surrendered |= isProtected || CombatFormulas.ShouldRequestSurrender(members.Count, conscious);
        }
    }
}

public static class CombatRandomExtensions
{
    /// <summary>
    /// The way the original tries its luck: a value of 0 never succeeds and one of 100 % always, without a roll. In
    /// between it is one more than it looks like, e.g. 11 % for a value of 10.
    /// </summary>
    public static bool Probe(this IRandom random, int value, int range)
    {
        System.ArgumentNullException.ThrowIfNull(random);
        if (value <= 0)
            return false;

        return value >= range || random.Generate(range) <= value;
    }
}
