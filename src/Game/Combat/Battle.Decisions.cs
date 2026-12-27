using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat;

// What those do who don't listen to the player. All of this happens before the first one moves, so an attack can
// miss because its target has gone by then.
public partial class Battle
{
    const int KizzTactic = 3; // Pick out the weakest
    const int AiTactic = 9; // Spare Tom

    int CountEnemiesInRow(Combatant x, int row) => Present.Count(y => y.IsParty != x.IsParty && CombatGrid.Row(y.Tile) == row);

    void DecideForMonster(Combatant monster)
    {
        monster.Order = CombatOrder.None;
        if (!IsEndMonster(monster) && !WantsToFight(monster))
        {
            Withdraw(monster);
            return;
        }

        if (monster.Quarry == null || monster.Quarry.IsGone)
            monster.Quarry = ChooseQuarry(monster);

        MonsterAi.ChooseNormalAction(monster.Abilities, () => Random.Generate(16), kind =>
        {
            switch (kind)
            {
                case MonsterAi.AvailableActions.Magic: TryMagic(monster); break;
                case MonsterAi.AvailableActions.Ranged: TryRanged(monster); break;
                case MonsterAi.AvailableActions.Melee: TryMelee(monster); break;
            }

            return monster.Order.Action != CombatAction.None;
        });
    }

    bool WantsToFight(Combatant monster) => !CombatFormulas.MoraleBroken(
        classBits: monster.Sheet.UnknownE,
        strategy: monster.Sheet.UnkownC,
        livingMonsters: Monsters.Count(),
        totalMonsters: _monsterCount,
        livingParty: Fighters.Count(),
        lp: LifePoints(monster),
        maxLp: monster.Sheet.Combat?.LifePoints?.Max ?? 1,
        sp: SpellPoints(monster),
        row: CombatGrid.Row(monster.Tile),
        morale: monster.Sheet.Morale);

    Combatant ChooseQuarry(Combatant monster)
    {
        switch (monster.Sheet.UnkownC)
        {
            case KizzTactic:
                return Present.Where(x => x.IsParty).OrderBy(x => x.Tile).MinBy(LifePoints);

            case AiTactic:
                uint targets = Present
                    .Where(x => x.IsParty && x.Participant.SheetId != Base.PartySheet.Tom)
                    .Aggregate(0u, (squares, x) => squares | CombatGrid.Bit(x.Tile));
                int tile = CombatGrid.Pick(targets, Random);
                return tile < 0 ? null : _tiles[tile];

            default: return null;
        }
    }

    // ------------------------------------------------------------------ magic

    const SpellTargets AtEnemies = SpellTargets.OneMonster | SpellTargets.RowOfMonsters | SpellTargets.AllMonsters;

    void TryMagic(Combatant monster)
    {
        // The price of a spell isn't compared with the points that are left: the rest is paid with life.
        var spells = (Conditions(monster) & CombatConditions.NoMagic) != 0 || SpellPoints(monster) == 0
            ? []
            : monster.Sheet.Magic.KnownSpells
                .Select(x => (Id: x, Data: Assets.LoadSpell(x)))
                .Where(x => x.Data is { Cost: > 0 } && (x.Data.Environments & SpellEnvironments.Combat) != 0 && (x.Data.Targets & AtEnemies) != 0)
                .OrderBy(x => x.Data.OffsetInClass)
                .ToList();

        if (spells.Count == 0)
        {
            monster.Abilities &= ~MonsterAi.AvailableActions.Magic; // He won't try again
            return;
        }

        // With somebody special in mind it is a spell just for him, if possible
        var kind = AtEnemies;
        if (monster.Quarry != null)
        {
            kind = new[] { SpellTargets.OneMonster, SpellTargets.RowOfMonsters, SpellTargets.AllMonsters }
                .First(x => spells.Any(y => (y.Data.Targets & x) != 0));
        }

        var choice = spells.Where(x => (x.Data.Targets & kind) != 0).ToList();
        var (spell, data) = choice[Random.Generate(choice.Count)];
        int tile;
        if ((data.Targets & SpellTargets.OneMonster) != 0)
            tile = monster.Quarry?.Tile ?? CombatGrid.Pick(EnemiesOf(monster), Random);
        else if ((data.Targets & SpellTargets.RowOfMonsters) != 0)
            tile = monster.Quarry?.Tile ?? CombatGrid.Columns * (CountEnemiesInRow(monster, 3) > CountEnemiesInRow(monster, 4) ? 3 : 4);
        else
            tile = CombatGrid.Columns * 3;

        monster.Order = new CombatOrder(CombatAction.CastSpell, tile, spell);
    }

    // ------------------------------------------------------------------ weapons

    void TryRanged(Combatant monster)
    {
        if ((Conditions(monster) & CombatConditions.NoAttack) != 0)
            return;

        if (FindWorn(monster, ItemType.LongRangeWeapon) is { } weapon && CombatEquipment.IsLoaded(monster.Sheet.Inventory, weapon, Assets.LoadItem))
            AimShot(monster);
        else
            TakeUpNewWeapon(monster);
    }

    void TryMelee(Combatant monster)
    {
        if ((Conditions(monster) & CombatConditions.NoAttack) != 0)
            return;

        if (FindWorn(monster, ItemType.CloseRangeWeapon) != null || BaseDamage(monster) > 0)
            AimBlow(monster);
        else
            TakeUpNewWeapon(monster);
    }

    void TakeUpNewWeapon(Combatant monster)
    {
        ItemType? kind = null;
        Change(monster, x => kind = CombatEquipment.TakeUpNewWeapon(x.Inventory, Assets.LoadItem, LeaveBehind, OriginalFaults));
        if (kind == null)
        {
            if (BaseDamage(monster) <= 0)
            {
                monster.Abilities &= ~(MonsterAi.AvailableActions.Melee | MonsterAi.AvailableActions.Ranged);
                return;
            }

            kind = ItemType.CloseRangeWeapon; // Teeth and claws
        }

        if (kind == ItemType.LongRangeWeapon)
            AimShot(monster);
        else
            AimBlow(monster);
    }

    void AimShot(Combatant monster)
    {
        uint targets = EnemiesOf(monster);
        int tile = monster.Quarry?.Tile ?? CombatGrid.Pick(targets, Random);
        if (CombatGrid.Contains(targets, tile))
            monster.Order = new CombatOrder(CombatAction.Ranged, tile);
    }

    void AimBlow(Combatant monster)
    {
        uint targets = EnemiesOf(monster) & CombatGrid.Around(monster.Tile);
        if (targets != 0)
        {
            int tile = monster.Quarry != null && CombatGrid.Contains(targets, monster.Quarry.Tile)
                ? monster.Quarry.Tile
                : CombatGrid.Pick(targets, Random);
            monster.Order = new CombatOrder(CombatAction.Melee, tile);
            return;
        }

        int goal = monster.Quarry?.Tile ?? CombatGrid.Pick(EnemiesOf(monster), Random);
        if (goal >= 0)
            Approach(monster, CombatGrid.Column(goal));
    }

    // ------------------------------------------------------------------ ways

    /// <summary>Straight ahead if possible, otherwise diagonally, otherwise to the side, always towards the column of the target.</summary>
    void Approach(Combatant monster, int column)
    {
        // Whoever is in the right column already gives way to the right
        FindWay(monster, 1, CombatGrid.LastRow - 1, (squares, tile) => TryStep(squares, tile, column < CombatGrid.Column(tile) ? -1 : 1));
    }

    /// <summary>Flee from the last row, or go back there.</summary>
    void Withdraw(Combatant x)
    {
        x.Order = CombatOrder.None;
        int lastRow = x.IsParty ? CombatGrid.LastRow : 0;
        if (CombatGrid.Row(x.Tile) == lastRow)
        {
            if ((Conditions(x) & CombatConditions.NoFlight) == 0)
                x.Order = new CombatOrder(CombatAction.Retreat, x.Tile);
            return;
        }

        FindWay(x, x.IsParty ? 1 : -1, lastRow, (squares, tile) =>
        {
            int side = Random.Generate(100) >= 50 ? -1 : 1;
            int next = TryStep(squares, tile, side);
            return next >= 0 ? next : TryStep(squares, tile, -side);
        });
    }

    static int TryStep(uint squares, int tile, int side)
    {
        int column = CombatGrid.Column(tile) + side;
        return column is >= 0 and < CombatGrid.Columns && CombatGrid.Contains(squares, tile + side) ? tile + side : -1;
    }

    /// <summary>Walk as far as possible without ever going back to a square.</summary>
    /// <param name="x">Who is walking</param>
    /// <param name="direction">1 = towards the party</param>
    /// <param name="lastRow">Nobody wants to go further than this row</param>
    /// <param name="stepAside">Finds one of the free squares beside a square</param>
    void FindWay(Combatant x, int direction, int lastRow, Func<uint, int, int> stepAside)
    {
        uint free = ReachOf(x) & ~DestinationsOfFriends(x);
        if (free == 0)
            return;

        var path = new List<int>();
        int tile = x.Tile;
        for (int step = 0; step < StepsPerRound(x); step++)
        {
            int next = -1;
            bool isAtTheEnd = direction > 0 ? CombatGrid.Row(tile) >= lastRow : CombatGrid.Row(tile) <= lastRow;
            if (!isAtTheEnd)
            {
                int ahead = tile + direction * CombatGrid.Columns;
                next = CombatGrid.Contains(free, ahead) ? ahead : stepAside(free, ahead);
            }
            else if (x.IsParty || direction < 0) // Whoever withdraws has arrived
                break;

            if (next < 0)
                next = stepAside(free, tile);
            if (next < 0)
                break;

            free &= ~CombatGrid.Bit(tile);
            tile = next;
            path.Add(tile);
        }

        if (path.Count > 0)
            x.Order = new CombatOrder(CombatAction.Move, path);
    }

    // ------------------------------------------------------------------ out of control

    void DecideWithoutControl(Combatant x)
    {
        x.Order = CombatOrder.None;
        switch (MonsterAi.ResolveStatusBehavior(Conditions(x)))
        {
            case MonsterAi.StatusOutcome.Flee:
                Withdraw(x);
                break;

            case MonsterAi.StatusOutcome.InsaneRandomAct:
                bool attackFirst = MonsterAi.ChooseActionAFirst(Random.Generate(8));
                if (attackFirst)
                    AttackAnybody(x);
                if (x.Order.Action == CombatAction.None)
                    WalkAnywhere(x);
                if (!attackFirst && x.Order.Action == CombatAction.None)
                    AttackAnybody(x);
                break;
        }
    }

    void WalkAnywhere(Combatant x)
    {
        int tile = CombatGrid.Pick(ReachOf(x) & ~DestinationsOfFriends(x), Random);
        if (tile >= 0)
            x.Order = new CombatOrder(CombatAction.Move, tile);
    }

    void AttackAnybody(Combatant x)
    {
        uint targets = Present.Where(y => y != x).Aggregate(0u, (squares, y) => squares | CombatGrid.Bit(y.Tile));
        var action = CombatAction.Ranged;
        if (FindWorn(x, ItemType.LongRangeWeapon) is { } weapon)
        {
            if (!CombatEquipment.IsLoaded(x.Sheet.Inventory, weapon, Assets.LoadItem))
                return;
        }
        else
        {
            action = CombatAction.Melee;
            targets &= CombatGrid.Around(x.Tile);
        }

        int tile = CombatGrid.Pick(targets, Random);
        if (tile >= 0)
            x.Order = new CombatOrder(action, tile);
    }
}
