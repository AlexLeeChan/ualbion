using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Magic;

namespace UAlbion.Game.Combat;

// The orders of the player. They stay until they are carried out for good or make no sense any more.
public partial class Battle
{
    bool _hasAdvanced;
    (Combatant Actor, CombatAction Action, SpellId Spell, ItemId Item, ItemSlotId? Slot, uint Allowed, int Blinking)? _pick;

    Combatant FindMember(SheetId id) => Present.FirstOrDefault(x => x.IsParty && x.Participant.SheetId == id);

    ItemData FindWorn(Combatant x, ItemType type) => CombatEquipment.FindWorn(x.Sheet?.Inventory, type, Assets.LoadItem);

    /// <summary>The squares with somebody of the other side</summary>
    uint EnemiesOf(Combatant x) => Present.Where(y => y.IsParty != x.IsParty).Aggregate(0u, (squares, y) => squares | CombatGrid.Bit(y.Tile));

    /// <summary>The squares where somebody can go, no matter whether others want to go there as well</summary>
    uint ReachOf(Combatant x)
    {
        uint area = x.IsParty ? CombatGrid.PartyArea : CombatGrid.MonsterArea;
        uint taken = Present.Aggregate(0u, (squares, y) => squares | CombatGrid.Bit(y.Tile));
        return CombatGrid.Around(x.Tile, StepsPerRound(x)) & area & ~taken;
    }

    /// <summary>The squares that others of the same side are going to</summary>
    uint DestinationsOfFriends(Combatant x) => Present
        .Where(y => y != x && y.IsParty == x.IsParty && y.Order.Action == CombatAction.Move)
        .Aggregate(0u, (squares, y) => squares | CombatGrid.Bit(y.Order.Target));

    /// <summary>
    /// Which squares can be chosen for an order. If there aren't any, the text says why.
    /// </summary>
    (CombatAction Action, uint Allowed, uint Refused, Base.SystemText Text) FindTargets(Combatant actor, CombatAction action, SpellId spellId)
    {
        switch (action)
        {
            case CombatAction.Melee:
            case CombatAction.Ranged:
            {
                // Whoever carries a long-range weapon shoots, even if somebody stands right in front of him
                uint enemies = EnemiesOf(actor);
                if (FindWorn(actor, ItemType.LongRangeWeapon) is { } weapon)
                {
                    if (!CombatEquipment.IsLoaded(actor.Sheet.Inventory, weapon, Assets.LoadItem))
                        return (CombatAction.Ranged, 0, 0, Base.SystemText.CombatMsg_LongRangeWeaponHasNoAmmo);
                    return (CombatAction.Ranged, enemies, 0, enemies == 0 ? Base.SystemText.CombatMsg_NoTargetsForAttack : Base.SystemText.CombatMsg_AttackWhom);
                }

                uint near = enemies & CombatGrid.Around(actor.Tile);
                return (CombatAction.Melee, near, 0, near == 0 ? Base.SystemText.CombatMsg_NoTargetsInRange : Base.SystemText.CombatMsg_AttackWhom);
            }

            case CombatAction.Move:
            {
                uint reach = ReachOf(actor);
                uint refused = DestinationsOfFriends(actor) & reach;
                uint free = reach & ~refused;
                return (action, free, refused, free == 0 ? Base.SystemText.CombatMsg_NowhereToMove : Base.SystemText.CombatMsg_MoveWhere);
            }

            case CombatAction.CastSpell:
            case CombatAction.UseItem:
            {
                uint friends = Present.Where(x => x.IsParty == actor.IsParty).Aggregate(0u, (squares, x) => squares | CombatGrid.Bit(x.Tile));
                if (SpellRule.Get(spellId)?.Kind == SpellKind.Blink)
                    return (action, Present.Aggregate(0u, (squares, x) => squares | CombatGrid.Bit(x.Tile)), 0, Base.SystemText.Magic_TeleportWho);

                return (Assets.LoadSpell(spellId)?.Targets ?? 0) switch
                {
                    SpellTargets.MapTile when SpellRule.IsForRowOfSquares(spellId) => (action, CombatGrid.MonsterArea, 0, Base.SystemText.Magic_CastSpellOnWhichRowOfMonsters),
                    SpellTargets.Party => (action, friends, 0, Base.SystemText.Magic_CastSpellOnWhichMember),
                    SpellTargets.OneMonster => (action, EnemiesOf(actor), 0, Base.SystemText.Magic_CastSpellOnWhichMonster),
                    SpellTargets.RowOfMonsters => (action, CombatGrid.MonsterArea, 0, Base.SystemText.Magic_CastSpellOnWhichRowOfMonsters),
                    SpellTargets.MapTile => (action, CombatGrid.MonsterArea, 0, Base.SystemText.Magic_CastSpellOnWhatTacticalSquare),
                    _ => (action, 0, 0, 0) // Nothing to choose
                };
            }

            default: return (action, 0, 0, 0);
        }
    }

    /// <summary>Why somebody can't do this now, or nothing if he can</summary>
    static Base.SystemText? FindObstacle(Combatant x, CombatAction action)
    {
        bool isForbidden = (Conditions(x) & CombatConditions.Forbidding(action)) != 0;
        return action switch
        {
            CombatAction.Melee or CombatAction.Ranged when isForbidden => Base.SystemText.Combat_CannotAttack,
            CombatAction.Melee or CombatAction.Ranged when BaseDamage(x) <= 0 => Base.SystemText.Combat_CannotCauseDamage,
            CombatAction.Move when isForbidden => Base.SystemText.Combat_UnableToMove,
            CombatAction.Retreat when isForbidden || CombatGrid.Row(x.Tile) != CombatGrid.LastRow => Base.SystemText.Combat_CannotGetAway,
            CombatAction.CastSpell or CombatAction.UseItem when isForbidden => Base.SystemText.SpellSelect_CannotBeCastHereAndNow,
            _ => null
        };
    }

    public Base.SystemText? GetObstacle(State.ICombatParticipant participant, CombatAction action)
        => Find(participant) is { IsGone: false } x ? FindObstacle(x, action) : null;

    static bool NeedsTarget(CombatAction action, Base.SystemText text)
        => action is CombatAction.Move or CombatAction.Melee or CombatAction.Ranged || text != 0;

    void ForgetDamage()
    {
        foreach (var combatant in _combatants)
            combatant.LastDamage = 0;
    }

    void OnBeginPick(BeginCombatTargetPickEvent e)
    {
        EndPick();
        ForgetDamage();
        if (_roundInProgress || FindMember(e.Actor) is not { IsOutOfControl: false } actor)
            return;

        if (FindObstacle(actor, e.Action) is { } obstacle)
        {
            Say(obstacle);
            return;
        }

        var (action, allowed, refused, text) = FindTargets(actor, e.Action, e.Spell);
        if (!NeedsTarget(action, text))
        {
            actor.Order = new CombatOrder(action, actor.Tile, e.Spell, e.Item) { Slot = e.Slot };
            return;
        }

        Say(text);
        if (allowed == 0)
            return;

        _pick = (actor, action, e.Spell, e.Item, e.Slot, allowed, -1);
        Raise(new CombatSquaresEvent(allowed, refused, text == Base.SystemText.Magic_CastSpellOnWhichRowOfMonsters));
    }

    void OnTilePicked(int tile)
    {
        if (_pick is not { } pick || !CombatGrid.Contains(pick.Allowed, tile))
            return;

        // Whoever is teleported needs a second square
        if (pick.Blinking < 0 && _tiles[tile] is { } traveller && SpellRule.Get(pick.Spell)?.Kind == SpellKind.Blink)
        {
            uint destinations = BlinkDestinations(traveller);
            _pick = pick with { Allowed = destinations, Blinking = tile };
            Say(Base.SystemText.Magic_TeleportWhere);
            Raise(new CombatSquaresEvent(destinations, 0));
            return;
        }

        pick.Actor.Order = pick.Blinking < 0
            ? new CombatOrder(pick.Action, tile, pick.Spell, pick.Item) { Slot = pick.Slot }
            : new CombatOrder(pick.Action, pick.Blinking, pick.Spell, pick.Item) { Destination = tile, Slot = pick.Slot };
        EndPick();
        Info($"[Combat] {pick.Actor}");
    }

    void EndPick()
    {
        if (_pick == null)
            return;

        _pick = null;
        Raise(new CombatSquaresEvent(0, 0));
        Raise(new Events.DescriptionTextEvent(null));
    }

    /// <summary>An order given in one go, by a script or a test. It has to obey the same rules.</summary>
    void OnQueueAction(QueueCombatActionEvent e)
    {
        ForgetDamage();
        if (_roundInProgress || FindMember(e.Actor) is not { IsOutOfControl: false } actor)
            return;

        if (FindObstacle(actor, e.Action) is { } obstacle)
        {
            Info($"[Combat] {e} refused");
            Say(obstacle);
            return;
        }

        if (e.Action is CombatAction.None or CombatAction.Retreat)
        {
            actor.Order = e.Action == CombatAction.None ? CombatOrder.None : new CombatOrder(e.Action, actor.Tile);
            return;
        }

        var spell = e.Spell.IsNone && !e.Item.IsNone ? Assets.LoadItem(e.Item)?.Spell ?? default : e.Spell;
        var (action, allowed, _, text) = FindTargets(actor, e.Action, spell);
        int target = e.TargetTile;
        if (!NeedsTarget(action, text))
            target = actor.Tile;
        else if (target < 0) // No wish: the first one possible
            target = CombatGrid.Pick(allowed, FirstOne.Instance);

        if (NeedsTarget(action, text) && !CombatGrid.Contains(allowed, target))
        {
            Info($"[Combat] {e} refused");
            Say(text);
            return;
        }

        int destination = -1;
        if (SpellRule.Get(spell)?.Kind == SpellKind.Blink)
        {
            uint destinations = BlinkDestinations(_tiles[target]);
            destination = e.Destination >= 0 ? e.Destination : CombatGrid.Pick(destinations, FirstOne.Instance);
            if (!CombatGrid.Contains(destinations, destination))
            {
                Info($"[Combat] {e} refused");
                Say(Base.SystemText.Magic_TeleportWhere);
                return;
            }
        }

        actor.Order = new CombatOrder(action, target, spell, e.Item) { Destination = destination };
    }

    sealed class FirstOne : IRandom
    {
        public static FirstOne Instance { get; } = new();
        public int Generate(int max) => 0;
    }

    /// <summary>After each round: which orders still make sense?</summary>
    void CheckOrders()
    {
        foreach (var member in Present.Where(x => x.IsParty && !IsStillPossible(x)).ToList())
            member.Order = CombatOrder.None;
    }

    bool IsStillPossible(Combatant x)
    {
        var order = x.Order;
        if (order.Action is not (CombatAction.None or CombatAction.Move or CombatAction.Retreat)
            && (Conditions(x) & CombatConditions.Forbidding(order.Action)) != 0)
        {
            return false;
        }

        switch (order.Action)
        {
            case CombatAction.Move:
                return _tiles[order.Target] == null;

            case CombatAction.Melee:
            case CombatAction.Ranged:
                return CombatGrid.Contains(EnemiesOf(x), order.Target)
                       && BaseDamage(x) > 0
                       && FindWorn(x, ItemType.LongRangeWeapon) != null == (order.Action == CombatAction.Ranged);

            case CombatAction.CastSpell:
                return Assets.LoadSpell(order.Spell) is { } spell
                       && spell.Cost <= SpellPoints(x)
                       && HasSpellTarget(x, spell, order.Target);

            case CombatAction.UseItem:
                return FindThing(x) != null
                       && Assets.LoadSpell(order.Spell) is { } magic
                       && HasSpellTarget(x, magic, order.Target)
                       && (!OriginalFaults || order.Spell == _lastSpellOfTheRound); // Any other item forgets its order

            default: return true;
        }
    }

    bool HasSpellTarget(Combatant caster, SpellData spell, int tile)
        => spell.Targets is 0 || SpellRule.Get(spell.Id)?.Kind is SpellKind.Trap or SpellKind.RemoveTrap || FindSpellTargets(caster, spell, tile).Count > 0;

    /// <summary>
    /// The party moves towards the enemy, i.e. everything else comes one row closer. This happens at once, but not
    /// more than once per round and only when there is enough room.
    /// </summary>
    async AlbionTask AdvanceParty()
    {
        if (_roundInProgress || _combatEnded)
            return;

        if (_hasAdvanced)
        {
            Say(Base.SystemText.Combat_PartyHasAlreadyAdvanced);
            return;
        }

        if (!CanAdvance)
            return;

        EndPick();
        _hasAdvanced = true;
        _roundInProgress = true;
        Raise(new Gui.Combat.CombatDialog.ShowCombatDialogEvent(false));
        foreach (var monster in Monsters.OrderByDescending(x => x.Tile).ToList())
            PutOn(monster, [monster.Tile + CombatGrid.Columns]);

        for (int tile = CombatGrid.Size - 1; tile >= CombatGrid.Columns; tile--)
            (_traps[tile], _traps[tile - CombatGrid.Columns]) = (_traps[tile - CombatGrid.Columns], null);

        await Settle();
        _roundInProgress = false;
        Raise(new Gui.Combat.CombatDialog.ShowCombatDialogEvent(true));
    }

    public bool CanAdvance => Monsters.All(x => CombatGrid.Row(x.Tile) < 2);
}
