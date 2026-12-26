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
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Combat;

// Messages, loot and experience
public partial class Battle
{
    /// <summary>One notch of the option "combat text delay"</summary>
    const float SecondsPerNotch = 0.05f;

    readonly Queue<IText> _messages = [];
    float _messageUntil;

    /// <summary>
    /// Have something to say. While the player is giving orders it is said at once. During a round it has to wait until
    /// the last message has been there for long enough to be read, see <see cref="Talk"/>.
    /// </summary>
    void Say(
        Base.SystemText text,
        Combatant actor = null,
        Combatant victim = null,
        ItemData weapon = null,
        Combatant subject = null,
        params object[] args)
    {
        if (TryResolve<ITextFormatter>() is not { } tf)
            return;

        var people = new List<(Token, object)>();
        void Mention(Token token, object value) { if (value != null) people.Add((token, value)); }
        Mention(Token.Victim, victim?.Sheet);
        Mention(Token.Weapon, weapon);
        Mention(Token.Subject, subject?.Sheet);
        Mention(Token.Combatant, actor?.Sheet);

        var message = tf.Format((TextId)text, people, args);
        TraceLog.Emit("combat_text", ("id", (int)text), ("actor", actor?.Participant.SheetId), ("victim", victim?.Participant.SheetId ?? subject?.Participant.SheetId));
        if (_roundInProgress)
            _messages.Enqueue(message);
        else
            Raise(new DescriptionTextEvent(message));
    }

    /// <summary>Show everything there is to say. This is what gives a round its pace.</summary>
    async AlbionTask Talk()
    {
        while (_messages.TryDequeue(out var message))
        {
            if (_time < _messageUntil)
                await Pause(_messageUntil - _time);

            Raise(new DescriptionTextEvent(message));
            _messageUntil = _time + ReadVar(V.User.Gameplay.CombatDelay) * SecondsPerNotch;
        }
    }

    /// <summary>A window that the player has to close</summary>
    async AlbionTask ShowWindow(Base.SystemText text, params object[] args)
    {
        if (TryResolve<ITextFormatter>() is not { } tf || TryResolve<IDialogManager>() is not { } dialogs)
            return;

        var message = tf.Format((TextId)text, args);
        await dialogs.AddDialog(depth => new TextDialog(message, default, depth)).Task;
    }

    // ------------------------------------------------------------------ what is left of the enemy

    readonly List<ItemSlot> _loot = [];
    int _lootGold;
    int _lootRations;
    int _experience;

    bool HasSpoils => _experience > 0 || _loot.Count > 0 || _lootGold > 0 || _lootRations > 0;

    void LeaveBehind(ItemSlot slot)
    {
        if (slot.Item.Type != Config.AssetType.Item)
            return;

        // Things of the same kind on one pile
        bool isStackable = Assets.LoadItem(slot.Item)?.IsStackable == true;
        var pile = isStackable ? _loot.Find(x => x.Item == slot.Item && x.Flags == slot.Flags && x.Amount + slot.Amount <= ItemSlot.MaxItemCount) : null;
        if (pile != null)
            pile.Amount += slot.Amount;
        else
            _loot.Add(new ItemSlot(default).Set(slot.Item, slot.Amount, slot.Flags, slot.Charges, slot.Enchantment));
    }

    void LeaveBehind(Combatant monster)
    {
        var inventory = monster.Sheet.Inventory;
        if (inventory == null)
            return;

        // What he wears first, as in the original
        foreach (var slot in monster.Monster.Sheet.Inventory.EnumerateAll().Where(x => !x.Item.IsNone).OrderBy(x => x.Id.Slot >= ItemSlotId.Neck ? 0 : 1).ToList())
            LeaveBehind(slot);

        _lootGold += inventory.Gold?.Amount ?? 0;
        _lootRations += inventory.Rations?.Amount ?? 0;
    }

    /// <summary>
    /// The experience is shared by everybody who is conscious at the end, even if he ran away. The things lie on a pile,
    /// everybody can take what he likes.
    /// </summary>
    async AlbionTask ShareSpoils()
    {
        bool isSomethingLeft = _loot.Count > 0 || _lootGold > 0 || _lootRations > 0;
        if (isSomethingLeft)
            await RaiseA(new CheckLeaderEvent()); // He stands in front of it

        var loot = isSomethingLeft
            ? RaiseA(new ShowBattleLootEvent(_loot, _lootGold, _lootRations))
            : AlbionTask.CompletedTask;

        var members = Resolve<IParty>().StatusBarOrder
            .Where(x => (x.Effective.Combat.Conditions & PlayerConditions.Unconscious) == 0)
            .ToList();

        if (members.Count == 0)
            await ShowWindow(Base.SystemText.PostCombat_NoOneGainedAnyExperience);
        else
        {
            int share = Math.Clamp(_experience / members.Count, 1, ushort.MaxValue); // Also for enemies that aren't worth anything
            Info($"[Combat] Victory: {_experience} experience points, {share} for each of {members.Count}");
            TraceLog.Emit("combat_xp", ("total", _experience), ("each", share), ("members", members.Count));
            await ShowWindow(Base.SystemText.PostCombat_EverybodyInThePartyGainsNExperiencePoints, share);
            foreach (var member in members)
                await RaiseA(new DataChangeEvent(member.Id, ChangeProperty.Experience, NumericOperation.AddAmount, (ushort)share)); // May tell of a new level
        }

        await loot;
    }
}
