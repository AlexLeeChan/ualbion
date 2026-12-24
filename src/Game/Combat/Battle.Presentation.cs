using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Combat;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

// Messages, loot and experience
public partial class Battle
{
    /// <summary>
    /// Show a combat system message in the status/description area. The original engine's
    /// ShowSystemMessage (fcn.0002f85d) prints SYSTEXTS entries during combat — 443/444/445
    /// for movement, 762..773 for per-condition turn messages (fcn.000363c2 emits
    /// 762 + conditionIndex). "{NAME}" texts take the combatant's display name.
    /// </summary>
    void ShowCombatMessage(Base.SystemText text, ICombatParticipant subject = null)
    {
        var tf = TryResolve<Text.ITextFormatter>();
        if (tf == null)
            return;
        // The SYSTEXT's {NAME} resolves the formatter's *active context entity*, not a string
        // arg — so seed it with this combatant. Passing the name as a plain argument (the old
        // code) left {NAME} unresolved → literal "NAME" on screen. Belt-and-braces: set the
        // GameState Combatant context (covers a SYSTEXT that re-issues a {COMBATANT} token, which
        // would otherwise re-read the global and clobber the implicit seed) AND prepend an
        // implicit Combatant token (covers a bare {NAME} with no context token in the SYSTEXT).
        var sheet = subject?.Effective;
        if (subject != null)
            Raise(new SetContextEvent(UAlbion.Game.Text.ContextType.Combatant, (AssetId)subject.SheetId));
        var source = sheet == null
            ? tf.Format(text)
            : tf.Format(text, new System.Collections.Generic.List<(Text.Token, object)> { (Text.Token.Combatant, sheet) });
        Raise(new DescriptionTextEvent(source));
    }

    /// <summary>
    /// The condition message for a combatant whose turn is affected, in the original's
    /// priority order (SYSTEXTS 762..773). Null when no relevant condition is present.
    /// </summary>
    static Base.SystemText? ConditionMessage(UAlbion.Formats.Assets.Sheets.PlayerConditions conds)
    {
        if ((conds & UAlbion.Formats.Assets.Sheets.PlayerConditions.Unconscious) != 0) return Base.SystemText.Condition_XIsUnconscious;
        if ((conds & UAlbion.Formats.Assets.Sheets.PlayerConditions.Paralysed) != 0)   return Base.SystemText.Condition_XIsUnableToMove;
        if ((conds & UAlbion.Formats.Assets.Sheets.PlayerConditions.Asleep) != 0)      return Base.SystemText.Condition_XIsAsleep;
        if ((conds & UAlbion.Formats.Assets.Sheets.PlayerConditions.Panicking) != 0)   return Base.SystemText.Condition_XIsPanicking;
        if ((conds & UAlbion.Formats.Assets.Sheets.PlayerConditions.Insane) != 0)      return Base.SystemText.Condition_XHasGoneInsane;
        return null;
    }

    /// <summary>
    /// Monsters leave the grid when killed (the original plays a death animation then
    /// clears the cell). Party members stay — unconscious bodies remain visible.
    /// </summary>
    // Post-combat loot, RE'd from MAIN.EXE fcn.0004e124 (monster-death dump): a killed
    // monster's equipped items + backpack + gold (sheet+0x18) + rations (sheet+0x1A) go
    // into the loot list; broken party gear is added here too (fcn.000665ce moves it to
    // the same list). Presented at victory in the battle-loot window.
    readonly Dictionary<ItemId, int> _loot = [];
    int _lootGold;
    int _lootRations;

    void AddLoot(ItemId item, int amount)
    {
        if (item.IsNone || amount <= 0)
            return;
        _loot.TryGetValue(item, out int existing);
        _loot[item] = existing + amount;
    }

    void RemoveMonsterCorpse(ICombatParticipant p)
    {
        if (p == null || p.SheetId.Type == AssetType.PartySheet)
            return;
        int tile = TileOf(p);
        if (tile >= 0)
            _tiles[tile] = null;
        _corpses.Add(p);
        _xpPool += p.Effective?.ExperienceReward ?? 0;
        CollectMonsterLoot(p);
    }

    void CollectMonsterLoot(ICombatParticipant p)
    {
        var inv = p.Effective?.Inventory;
        if (inv == null)
            return;

        foreach (var slot in inv.EnumerateAll())
            if (slot != null && slot.Item.Type == AssetType.Item)
                AddLoot(slot.Item, Math.Max(1, (int)slot.Amount));

        _lootGold += inv.Gold?.Amount ?? 0;
        _lootRations += inv.Rations?.Amount ?? 0;
    }

    void AwardExperience()
    {
        if (_xpPool <= 0)
            return;

        var living = LiveParticipants(forParty: true).ToList();
        if (living.Count == 0)
            return;

        int each = Math.Max(1, _xpPool / living.Count);
        foreach (var member in living)
        {
            var target = TryToTarget(member);
            if (target == null)
                continue;
            Raise(new DataChangeEvent(target.Value, ChangeProperty.Experience, NumericOperation.AddAmount, (ushort)Math.Min(ushort.MaxValue, each)));
        }

        Info($"[Combat] Victory: {_xpPool} XP pooled, {each} each to {living.Count} living members");
        TraceLog.Emit("combat_xp", ("total", _xpPool), ("each", each), ("members", living.Count));
        _xpPool = 0;
    }
}
