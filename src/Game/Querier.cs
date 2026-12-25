using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game;

public class Querier : Component // : ServiceComponent<IQuerier>, IQuerier
{
#pragma warning disable CA1506 // '.ctor' is coupled with '66' different types from '15' different namespaces. Rewrite or refactor the code to decrease its class coupling below '41'.
    public Querier()
    {
        OnQuery<          QueryVerbEvent, bool>(q => ((EventContext)Context).Source.Trigger == q.TriggerType);
        OnQuery<          QueryGoldEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().Party.TotalGold, q.Argument));
        OnQuery<       QueryRationsEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().Party.TotalRations, q.Argument));
        OnQuery<       QueryHasItemEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().Party.GetItemCount(q.ItemId), q.Immediate));
        OnQuery<QueryHasPartyMemberEvent, bool>(q => Resolve<IGameState>().Party.StatusBarOrder.Any(x => x.Id == q.PartyMemberId));
        OnQuery<          QueryHourEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().Time.Hour % System.Math.Max((int)q.Immediate, 1), q.Argument));
        OnQuery<        QueryLeaderEvent, bool>(q => Resolve<IGameState>().Party.Leader.Id == q.PartyMemberId);
        OnQuery<           QueryMapEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().MapId.Id, q.MapId.Id));
        OnQuery<QueryPreviousActionResultEvent, bool> (_ => ((EventContext)Context).LastEventResult);
        OnQuery<   QueryRandomChanceEvent, bool>(q => q.Operation != QueryOperation.NonZero && FormatUtil.Compare(q.Operation, Resolve<IRandom>().Generate(100), q.Argument)); // 0 to 99, "at most 5" is six of a hundred. Without a sign it never comes true (once in the data)
        OnQuery<         QuerySwitchEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().GetSwitch(q.SwitchId) ? 1 : 0, q.Immediate));
        OnQuery<         QueryTickerEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().GetTicker(q.TickerId), q.Immediate));
        OnQuery<    QueryTriggerTypeEvent, bool>(q => ((EventContext)Context).Source.Trigger == (TriggerType)q.Argument);
        OnQuery<       QueryUsedItemEvent, bool>(q =>
        {
            var ctx = (EventContext)Context;
            var used = ctx.UsedItemOverride ?? ctx.Source.AssetId; // change_used_item override, else the UseItem source
            if (used == (AssetId)q.ItemId)
                return true;

            // The original says so if the script has nothing to say itself
            if (ctx.Source.Trigger == TriggerType.UseItem && ctx.Node is IBranchNode { NextIfFalse: null })
                Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format(Base.SystemText.MapPopup_ThisItemDoesntWorkHere)));

            return false;
        });
        // change_used_item (RE docs/re/RE_OPCODES_FLAGS.md, handler 0x3bed3): the original CONSUMES one
        // of the tool the player just applied and GIVES one of the event's ItemId — an inventory
        // transformation (consume tool → receive product), guarded so the give only happens if the
        // consume succeeded. (We also keep the query-override so a later query used_item==X matches.)
        OnAsync<UAlbion.Formats.MapEvents.ChangeUsedItemEvent>(e =>
        {
            ChangeUsedItem(e);
            return TryResolve<IGiftManager>()?.Tell() ?? AlbionTask.CompletedTask;
        });
        // Not what it was named after either: it asks whether it was this person who has come to the square (TRIGGERING_NPC). One chain stands on
        // many squares and does something to whoever sets it off, e.g. sends one of three balls of fire back. Seen in the original on map 157.
        // The original compares numbers only, so the party counts as person 0. Events that don't belong to a map say no
        OnQuery<      QueryNpcActiveEvent, bool>(q => Context is EventContext { Source: { } source, EventSet.Id.Type: AssetType.Map } && source.NpcNumber == q.NpcNum);
        // Not what it was named after: it asks whether the party is waiting or sleeping (Waiting_flag). With it the feast in Jirinaar, the call
        // for the launch, the sun of the deserts and Khunag's offer leave the party in peace until it's awake. Seen in the original: the timer of
        // the feast goes on in the night, but the call comes with the first hour after it
        OnQuery<QueryScriptDebugModeEvent, bool>(_ => Resolve<IGameState>().IsWaiting);
        OnQuery<  QueryIsCurrentMap2DEvent, bool>(_ =>
        {
            var t = TryResolve<IMapManager>()?.Current?.MapData?.MapType;
            return t is UAlbion.Formats.Assets.Maps.MapType.TwoD or UAlbion.Formats.Assets.Maps.MapType.TwoDOutdoors;
        });
        OnQuery<   QueryDoorUnlockedEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().IsDoorOpen(q.DoorId) ? 1 : 0, q.Immediate));
        OnQuery<  QueryChestUnlockedEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().IsChestOpen(q.ChestId) ? 1 : 0, q.Immediate));
        // QRY-02: gender/class/race queries match if ANY party member qualifies (the original
        // opcode loops members 1..6), not just the current leader.
        OnQuery<         QueryGenderEvent, bool>(q => Resolve<IGameState>().Party.StatusBarOrder.Any(m => FormatUtil.Compare(q.Operation, (int)m.Effective.Gender, q.Immediate)));
        OnQuery<          QueryClassEvent, bool>(q => Resolve<IGameState>().Party.StatusBarOrder.Any(m => FormatUtil.Compare(q.Operation, (int)m.Effective.PlayerClass, q.Immediate)));
        OnQuery<           QueryRaceEvent, bool>(q => Resolve<IGameState>().Party.StatusBarOrder.Any(m => FormatUtil.Compare(q.Operation, (int)m.Effective.Race, q.Immediate)));
        OnQuery<            QueryDayEvent, bool>(q =>
        {
            int days = (int)(Resolve<IGameState>().Time - UAlbion.Formats.Assets.Save.SavedGame.Epoch).TotalDays;
            int modulo = q.Immediate == 0 ? 1 : q.Immediate;
            return FormatUtil.Compare(q.Operation, days % modulo, q.Argument);
        });

        OnQuery<QueryConsciousEvent, bool>(q =>
        {
            // Someone who isn't in the party can't take part in the conversation either.
            var state = Resolve<IGameState>();
            return state.Party?[q.PartyMemberId] != null
                && PlayerConditionMasks.CanAct(state.GetSheet(q.PartyMemberId.ToSheet()));
        });

        OnQuery<QueryEventUsedEvent, bool>(_ =>
        {
            var context = (EventContext)Context;
            var partner = TryResolve<IConversationManager>()?.Conversation?.Partner;
            if (context.EventSet?.Id.Type != AssetType.EventSet || context.CurrentAction == null || partner == null)
                return false;

            var entry = ConversationMemory.GetEntry(partner.Id, context.CurrentAction, Resolve<IWordLookup>());
            return Resolve<IGameState>().IsEventUsed(entry);
        });

        // UAlbion always plays the full game data — never the demo. (The demo build of
        // the original gated some content behind this query.)
        OnQuery<QueryDemoVersionEvent, bool>(_ => false);

        OnQueryAsync<PromptPlayerEvent, bool>(async q =>
        {
            var context = (EventContext)Context;
            if (context.Source == null)
                return false;

            var innerEvent = new YesNoPromptEvent(new StringId(context.EventSet.StringSetId, q.Argument)) { IsMandatory = true };
            return await RaiseQueryA(innerEvent);
        });

        OnQueryAsync<PromptPlayerNumericEvent, bool>(async q =>
        {
            var context = (EventContext)Context;
            if (context?.Source == null)
                return false;

            var innerEvent = new NumericPromptEvent(Base.SystemText.MsgBox_EnterNumber, 0, 9999) { IsMandatory = true };
            var result = await RaiseQueryA(innerEvent);
            return result == q.Argument;
        });

        OnQuery<QueryChainActiveEvent, bool>(q => !Resolve<IGameState>().IsChainDisabled(q.MapId, q.ChainNum));
        OnQuery<QueryNpcActiveOnMapEvent, bool>(q => !Resolve<IGameState>().IsNpcDisabled(q.MapId, q.NpcNum));
        // QRY-01: guard the NPC array against OOB (q.Immediate is a byte, Npcs is fixed-size) and
        // null slots, mirroring the QueryUnkC handler below.
        OnQuery<QueryNpcXEvent, bool>(q =>
        {
            var npcs = Resolve<IGameState>().Npcs;
            var npc = q.Immediate < npcs.Count ? npcs[q.Immediate] : null;
            return npc != null && FormatUtil.Compare(q.Operation, npc.X, q.Argument);
        });
        OnQuery<QueryNpcYEvent, bool>(q =>
        {
            var npcs = Resolve<IGameState>().Npcs;
            var npc = q.Immediate < npcs.Count ? npcs[q.Immediate] : null;
            return npc != null && FormatUtil.Compare(q.Operation, npc.Y, q.Argument);
        });

        // The four formerly-unknown opcodes, RE batch 5C (dispatcher table 0x3ca53):

        // 0x0C = FACING: imm 0xFF → the party's facing quadrant (camera yaw, 0..3);
        // else NPC #imm's facing. Compared with the usual comparator.
        OnQuery<QueryUnkCEvent, bool>(q =>
        {
            var state = Resolve<IGameState>();
            int facing;
            if (q.Immediate == 0xFF)
            {
                facing = PartyFacingQuadrant();
            }
            else
            {
                var npc = q.Immediate < state.Npcs.Count ? state.Npcs[q.Immediate] : null;
                if (npc == null)
                    return false;
                facing = npc.Angle / 64 & 3; // 256-step angle → quadrant (INFERRED mapping)
            }
            return FormatUtil.Compare(q.Operation, facing, q.Argument);
        });

        // 0x19 = LEADER SPEAKS LANGUAGE: leaderSheet[+8] & (1 << arg); op/imm ignored.
        OnQuery<QueryUnk19Event, bool>(q =>
        {
            var langs = Resolve<IGameState>().Leader?.Languages ?? 0;
            return ((int)langs & (1 << q.Argument)) != 0;
        });

        // 0x1E = TIME-OF-DAY SCHEDULE TICK: Compare(tickOfDay % 1152, op, arg) — the
        // same 48-per-hour M-tick the NPC waypoint tables use.
        OnQuery<QueryUnk1EEvent, bool>(q =>
            FormatUtil.Compare(q.Operation, Resolve<IGameState>().MTicksToday, q.Argument));

        // 0x21 = "IS IT LIGHT ENOUGH": true unless the map uses dungeon lighting (map
        // flags & 3 == 1) and the effective light (max(Light-spell pct, party light-item
        // total), cap 100) is below 25. Operands ignored by the original.
        OnQuery<QueryUnk21Event, bool>(_ => Magic.DungeonLighting.IsLightEnough(
            Resolve<IGameState>(),
            Resolve<IParty>(),
            TryResolve<IMapManager>()?.Current?.MapData,
            Resolve<IAssetManager>()));

        // Query subtypes decoded in RE batch 7 (docs/re/RE_MISC7.md §A, dispatcher 0x3ca53).

        // 0x0B = MAP LIGHT-ENVIRONMENT: Compare(mapFlags & 3, op, arg) — 0 always-light,
        // 1 dungeon-lighting, 2 day/night. (fcn @0x3cdbb)
        OnQuery<QueryUnkBEvent, bool>(q =>
        {
            int env = (int)Resolve<IGameState>().MapLight;
            return FormatUtil.Compare(q.Operation, env, q.Argument);
        });

        // 0x13 = LEADER LEVEL: Compare(leader.Level, op, arg). (fcn @0x3d0ca)
        OnQuery<QueryUnk13Event, bool>(q =>
            FormatUtil.Compare(q.Operation, Resolve<IGameState>().Leader?.Level ?? 0, q.Argument));

        // 0x25 = unconditional TRUE (its jump-table entry falls straight through to the merge —
        // the original never branches false here). The old `false` stub had the wrong polarity.
        OnQuery<QueryUnk25Event, bool>(_ => true);

        // 0x26 = LEADER SKILL[imm]: Compare(skill.Current, op, arg). imm 0 Melee / 1 Ranged /
        // 2 CriticalChance / 3 LockPicking. (fcn @0x3d…, word[sheet+imm*8+0x7A])
        OnQuery<QueryUnk26Event, bool>(q =>
        {
            var skills = Resolve<IGameState>().Leader?.Skills;
            int value = q.Immediate switch
            {
                0 => skills?.CloseCombat?.Current ?? 0,
                1 => skills?.RangedCombat?.Current ?? 0,
                2 => skills?.CriticalChance?.Current ?? 0,
                3 => skills?.LockPicking?.Current ?? 0,
                _ => 0
            };
            return FormatUtil.Compare(q.Operation, value, q.Argument);
        });

        // 0x27 = LEADER ATTRIBUTE[imm]: Compare(attr.Current, op, arg). imm 0..7 =
        // Strength..MagicTalent (word[sheet+imm*8+0x2A]). (CONFIRMED)
        OnQuery<QueryUnk27Event, bool>(q =>
        {
            var attrs = Resolve<IGameState>().Leader?.Attributes;
            int value = q.Immediate switch
            {
                0 => attrs?.Strength?.Current ?? 0,
                1 => attrs?.Intelligence?.Current ?? 0,
                2 => attrs?.Dexterity?.Current ?? 0,
                3 => attrs?.Speed?.Current ?? 0,
                4 => attrs?.Stamina?.Current ?? 0,
                5 => attrs?.Luck?.Current ?? 0,
                6 => attrs?.MagicResistance?.Current ?? 0,
                7 => attrs?.MagicTalent?.Current ?? 0,
                _ => 0
            };
            return FormatUtil.Compare(q.Operation, value, q.Argument);
        });

        // Still not implemented (need the chain's trigger context, which the current dispatch
        // doesn't thread through): 0x08 IsWordKnown(arg), 0x0D triggering-word match,
        // 0x24 triggering-item ItemType==arg. Default false = take the false branch. (docs/re/RE_MISC7 §A)
        OnQuery<QueryUnk8Event, bool>(_ => false);
        OnQuery<QueryUnkDEvent, bool>(_ => false);
        OnQuery<QueryUnk24Event, bool>(_ => false);
    }

    /// <summary>Camera yaw → facing quadrant 0..3 (the original's 0x153b38 word).</summary>
    int PartyFacingQuadrant()
    {
        var camera = TryResolve<UAlbion.Core.Visual.ICameraProvider>()?.Camera;
        if (camera == null)
            return 0;
        return (int)Entities.Map3D.Facing.FromLookDirection(camera.LookDirection);
    }
#pragma warning restore CA1506 // '.ctor' is coupled with '66' different types from '15' different namespaces. Rewrite or refactor the code to decrease its class coupling below '41'.

/*
        bool Query(QueryEvent query, Action<bool> continuation)
        {
            var context = Resolve<IEventManager>().Context;
            return InnerQuery(context, query, false, continuation);
        }

        public bool? QueryDebug(QueryEvent query)
        {
            if (query == null) throw new ArgumentNullException(nameof(query));
            var context = Resolve<IEventManager>().Context;
            bool result = true;
            InnerQuery(context, query, true, x => result = x);
            return result;
        }
*/

    void ChangeUsedItem(ChangeUsedItemEvent e)
    {
        if (Context is not EventContext c) return;
        var used = c.UsedItemOverride ?? c.Source.AssetId; // the tool being applied
        c.UsedItemOverride = (AssetId)e.ItemId;
        if (used.Type != AssetType.Item || e.ItemId.IsNone)
            return;

        // Only the one who uses it is asked. What he wears goes first, the new thing always comes into the backpack
        c.LastEventResult = false;
        var party = Resolve<IGameState>().Party;
        var user = c.CurrentAction is { Actor: ActionActor.PartyMember } action ? party[action.ActorId] : party.Leader;
        if (user == null)
            return;

        var inventoryId = new InventoryId(user.Id);
        var manager = Resolve<IInventoryManager>();
        var slot = ItemPromptEvent.ForThingsOf(user.Effective.Inventory, default).Options.Select(x => x.Slot).FirstOrDefault(x => x.Item == (ItemId)used);
        if (slot is { Amount: > 1 } && manager.IsBackpackFull(inventoryId))
        {
            var name = Resolve<IAssetManager>().LoadCharacterName(user.Effective);
            Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format((TextId)Base.SystemText.InvPopup_XHasNoSpaceLeft, name)));
            return;
        }

        if (slot == null || manager.TryTakeItems(inventoryId, null, (ItemId)used, 1) == 0)
            return;

        var product = new ItemSlot(new InventorySlotId(InventoryType.Temporary, 0, ItemSlotId.None));
        product.Set(e.ItemId, 1, 0, Resolve<IAssetManager>().LoadItem(e.ItemId)?.Charges ?? 0);
        c.LastEventResult = Resolve<IGiftManager>().Give(inventoryId, product) > 0; // What was worn leaves no room in the backpack, so something else may have to go
        Raise(new InventoryChangedEvent(inventoryId));
    }
}
