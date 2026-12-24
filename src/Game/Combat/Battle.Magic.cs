using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

// Spells, magic items, and the two events of a round that nobody causes: traps, and effects that wear off
public partial class Battle
{
    const int ItemSpellStrength = 50;
    SpellId _lastSpellOfTheRound;

    // Scripts can prevent party members from casting, see EventAction
    async AlbionTask CastWithScripts(Combatant caster)
    {
        var spell = Assets.LoadSpell(caster.Order.Spell);
        if (!caster.IsParty || spell == null)
        {
            await Cast(caster);
            return;
        }

        await Resolve<IEventActionManager>().Perform(EventAction.ForSpell(ActionType.CombatSpell, spell, caster.MemberId, async () =>
        {
            await Cast(caster);
            return true;
        }));
    }

    async AlbionTask Cast(Combatant caster)
    {
        var order = caster.Order;
        var spell = Assets.LoadSpell(order.Spell);
        if (spell == null)
            return;

        // Whoever is short of spell points pays the rest with his life, less if he has a lot of stamina. A member of the
        // party has to be able to afford it. A monster gives what it has and stays there without any life points: only
        // the next one who hurts it defeats it.
        int points = SpellPoints(caster);
        int stamina = caster.Sheet.Attributes?.Stamina?.Current ?? 0;
        int price = points >= spell.Cost ? 0 : (spell.Cost - points) * Math.Max(1, (100 - stamina) * 3 / 2 + 50) / 100;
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
            LoseLife(caster, price);
            if (LifePoints(caster) == 0)
                _fallen.Enqueue(caster);
            Say(Base.SystemText.Magic_XUsedLifePointsForMagic, subject: caster);
        }

        ChangeSpellPoints(caster, -Math.Min(points, spell.Cost));

        // RE'd mastery multiplier M = max(1, (mastery+50)/100); mastery is the per-spell
        // 0..10000 value grown by MagicTalent on each cast (docs/re/RE_COMBAT.md "Punch-list RE").
        ushort mastery = 0;
        caster.Sheet.Magic?.SpellStrengths?.TryGetValue(order.Spell, out mastery);
        int strength = Math.Max(1, (mastery + 50) / 100);
        GrowSpellMastery(caster, order.Spell);
        await ApplySpell(caster, spell, strength);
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
        Raise(new ConsumeItemChargeEvent(user.MemberId, order.Item));
        await ApplySpell(user, spell, ItemSpellStrength);
    }

    /// <summary>Whom a spell hits when it is cast at a square: always only those it is meant for.</summary>
    List<Combatant> FindSpellTargets(Combatant caster, SpellData spell, int tile)
    {
        var enemies = Present.Where(x => x.IsParty != caster.IsParty);
        var friends = Present.Where(x => x.IsParty == caster.IsParty);
        var targets = spell.Targets switch
        {
            _ when (spell.Targets & SpellTargets.AllMonsters) != 0 => enemies,
            _ when (spell.Targets & SpellTargets.RowOfMonsters) != 0 => enemies.Where(x => CombatGrid.Row(x.Tile) == CombatGrid.Row(tile)),
            _ when (spell.Targets & SpellTargets.OneMonster) != 0 => enemies.Where(x => x.Tile == tile),
            _ when (spell.Targets & SpellTargets.DeadParty) != 0 => friends, // The name is wrong, it is everybody
            _ when (spell.Targets & SpellTargets.Party) != 0 => friends.Where(x => x.Tile == tile),
            _ => []
        };

        return targets.OrderBy(x => x.Tile).ToList();
    }

    async AlbionTask ApplySpell(Combatant caster, SpellData spell, int strength)
    {
        var order = caster.Order;
        _lastSpellOfTheRound = order.Spell;

        // Some look for their victims themselves, or don't need any
        bool isForSquare = spell.Targets is 0 or SpellTargets.MapTile;
        bool choosesItself = SpellEffectRegistry.TryGet(order.Spell, out var effect) && effect is Spells.GoddessWrathEffect;
        var targets = isForSquare ? [] : FindSpellTargets(caster, spell, order.Target);
        if (targets.Count == 0 && !isForSquare)
        {
            Say(Base.SystemText.Magic_XSpellDoesNotHitAnybody, caster);
            caster.Order = CombatOrder.None;
            await Talk();
            return;
        }

        if (targets.Count > 0)
            Raise(new CombatSpellCastEvent(order.Spell, caster.Tile, targets.Select(x => x.Tile).ToList()));
        Raise(new CombatCastEvent(order.Spell)); // cast SFX (CombatAudio)

        foreach (var target in isForSquare || choosesItself ? [caster] : targets)
        {
            var before = CombatBuffs.KindsOf(target.Participant);
            var outcome = SpellEffectRegistry.Cast(order.Spell, BuildContext(caster, target, order.Target, strength));
            Info($"[Combat] {caster.Participant.SheetId} casts {order.Spell} at {target}: {outcome}");
            TraceLog.Emit("combat_cast", ("actor", caster.Participant.SheetId), ("spell", order.Spell), ("target", target.Participant.SheetId), ("outcome", outcome));
            foreach (var kind in CombatBuffs.KindsOf(target.Participant).Except(before))
                if (EffectTexts(kind) is { } texts)
                    Say(texts.Begin, args: target.Sheet);

            await Settle();
            await Talk();
            if (_combatEnded)
                return;
        }
    }

    SpellCastContext BuildContext(Combatant caster, Combatant target, int tile, int strength) => new()
    {
        Caster = caster?.Participant,
        Target = target.Participant,
        CombatTargetPosition = tile,
        SpellStrength = (byte)(caster?.Sheet?.Level ?? 1),
        MasteryMultiplier = strength,
        Random = max => Random.Generate(max),
        RaiseEvent = Raise,
        ApplyDamage = (x, amount) => Damage(Find(x), amount),
        ApplyHeal = (x, amount) => Heal(Find(x), amount),
        PlaceTrap = (square, trap) => _traps[square] ??= trap, // There is only room for one
        RemoveTrap = square => _traps[square] = null,
        GetLiveEnemies = () => Present.Where(x => x.IsParty != caster?.IsParty).OrderBy(x => x.Tile).Select(x => x.Participant).ToList(),
        GetAllies = () => Present.Where(x => x.IsParty == caster?.IsParty).Select(x => x.Participant).ToList(),
        HoursAwake = () => TryResolve<IGameState>()?.HoursSinceResting ?? 0,
        ModifySp = (x, delta) => ChangeSpellPoints(Find(x), delta),
        GetActiveSpellPct = (x, type) => ActiveSpell(Find(x), type),
        // Instant kill = LP wipe through the normal damage path so death / corpse /
        // XP-pool handling resolve identically (the original's fcn.0004e247).
        InstantKill = x => Damage(Find(x), Math.Max(1, LifePoints(Find(x)))),
        SoulRise = x => Raise(new CombatSoulRiseEvent(Find(x).Tile)), // banish dissolve VFX
        ApplyCondition = (x, condition) => SetCondition(Find(x), condition),
        GetConditions = x => Conditions(Find(x)),
        Withdraw = () =>
        {
            foreach (var member in Present.Where(x => x.IsParty).ToList())
                RunAway(member);
        },
        ReportDefence = (x, defence) => Say(defence switch
        {
            SpellDefence.Immune => Base.SystemText.Magic_ThisSpellHasNoEffectOnX,
            SpellDefence.Complete => Base.SystemText.Magic_XManagedToCompletelyDeflectTheSpell,
            SpellDefence.Partial => Base.SystemText.Magic_XManagedToPartiallyDeflectTheSpell,
            _ => Base.SystemText.Magic_XWasNotAbleToDeflectTheSpell
        }, args: x.Effective)
    };

    void GrowSpellMastery(Combatant caster, SpellId spellId)
    {
        // Mastery improves with use (RE post-cast fcn.000603ae: mastery += MagicTalent, cap 10000).
        var sheet = caster.IsParty ? TryResolve<IGameState>()?.GetSheet(caster.Participant.SheetId) : caster.Monster.Sheet;
        var strengths = sheet?.Magic?.SpellStrengths;
        int talent = sheet?.Attributes?.MagicTalent?.Current ?? 0;
        if (strengths == null || talent <= 0)
            return;

        strengths.TryGetValue(spellId, out var current);
        strengths[spellId] = CombatFormulas.GrowMastery(current, talent);

        // The effective sheet holds a copy that is only renewed by this
        if (caster.IsParty)
            Raise(new Events.Inventory.InventoryChangedEvent(new Formats.Assets.Inv.InventoryId(sheet.Id)));
        else
            caster.Monster.Refresh();
    }

    // ------------------------------------------------------------------ events of the round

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

            int strength = Spells.SpellSuccessGate.Margin(BuildContext(null, victim, tile, trap.Strength), victim.Participant);
            if (!trap.Stays)
                _traps[tile] = null;

            if (strength > 0)
                Damage(victim, Math.Max(1, strength * trap.Damage / 100));

            await Settle();
            await Talk();
            if (_combatEnded)
                return;
        }
    }

    static (Base.SystemText Begin, Base.SystemText End)? EffectTexts(CombatBuffs.BuffKind kind) => kind switch
    {
        CombatBuffs.BuffKind.Berserk => (Base.SystemText.CombatEffect_XHasBeenMagicallyAccelerated, Base.SystemText.CombatEffect_XMagicalAccelerationIsOver),
        CombatBuffs.BuffKind.Freeze => (Base.SystemText.CombatEffect_XIsFrozen, Base.SystemText.CombatEffect_XIsNotFrozenAnymore),
        CombatBuffs.BuffKind.Strength => (Base.SystemText.CombatEffect_XHasGoneBerserk, Base.SystemText.CombatEffect_XIsNoLongerBerserk), // One of several
        _ => null
    };

    async AlbionTask WearOffEffects()
    {
        foreach (var (participant, kind) in CombatBuffs.TickRound())
        {
            if (EffectTexts(kind) is not { } texts || Find(participant) is not { IsGone: false } x)
                continue;

            Say(texts.End, args: x.Sheet);
            await Talk();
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
