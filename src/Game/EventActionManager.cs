using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;

namespace UAlbion.Game;

/// <summary>
/// Lets the scripts react to actions (see <see cref="EventAction"/>). The order in which the event sets are asked:
/// in a conversation the partner, otherwise the map and then the acting party member. After that the other
/// members of the party in the order of the status bar, and finally the common sets for items, magic and
/// everything else. More than one set can react to the same action.
/// </summary>
public class EventActionManager : GameServiceComponent<IEventActionManager>, IEventActionManager
{
    readonly Dictionary<EventAction, Queue<Func<EventAction, AlbionTask>>> _pending = [];

    public EventActionManager()
    {
        OnAsync<ExecuteEvent>(OnExecute);
        OnAsync<SignalEvent>(OnSignal);
    }

    public async AlbionTask<bool> Perform(EventAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _pending[action] = BuildQueue(action);
        try { await Continue(action); }
        finally { _pending.Remove(action); }
        return action.IsSuccessful;
    }

    Queue<Func<EventAction, AlbionTask>> BuildQueue(EventAction action)
    {
        var queue = new Queue<Func<EventAction, AlbionTask>>();
        var partner = action.InCombat ? null : TryResolve<IConversationManager>()?.Conversation?.Partner;
        if (partner != null)
        {
            queue.Enqueue(x => AskPartner(x, partner));
        }
        else
        {
            queue.Enqueue(AskMap);
            if (action.Actor == ActionActor.PartyMember)
                queue.Enqueue(x => AskMember(x, x.ActorId, ActionRelation.Self));
        }

        foreach (var member in TryResolve<IParty>()?.StatusBarOrder ?? [])
        {
            var id = member.Id;
            if (action.Actor == ActionActor.PartyMember && action.ActorId == id)
                continue;

            if (partner?.Id == id.ToSheet())
                continue;

            var relation = action.Actor == ActionActor.Monster ? ActionRelation.Enemy : ActionRelation.Friend;
            queue.Enqueue(x => AskMember(x, id, relation));
        }

        queue.Enqueue(x => AskSet(x, Base.EventSet.InventoryItems, null).AsUntyped);
        queue.Enqueue(x => AskSet(x, Base.EventSet.SpellsUnused, null).AsUntyped);
        queue.Enqueue(x => x.FoundChain ? AlbionTask.CompletedTask : AskSet(x, Base.EventSet.FestivalTime, null).AsUntyped); // The default set
        return queue;
    }

    async AlbionTask Continue(EventAction action)
    {
        var queue = _pending[action];
        while (queue.TryDequeue(out var ask))
        {
            await ask(action);

            // The chain may have had the deed done (see OnExecute), then everyone has been asked already.
            if (action.IsDone)
                return;
        }

        if (action.IsDone || action.IsForbidden)
            return;

        if (action.Deed != null)
            action.IsSuccessful = await action.Deed();

        action.IsDone = true;
    }

    // Returns whether a chain was found
    async AlbionTask<bool> Run(EventAction action, IEventSet set, ushort? index, EventSource source)
    {
        if (index == null)
            return false;

        action.FoundChain = true;
        await RaiseA(new TriggerChainEvent(set, index.Value, source) { Action = action });
        return true;
    }

    async AlbionTask<bool> AskSet(EventAction action, EventSetId setId, ActionRelation? relation)
    {
        var set = setId.IsNone ? null : Assets.LoadEventSet(setId);
        if (set == null)
            return false;

        // When an item is used, the source has to be the item so that change_used_item knows what to change.
        var sourceId = action.Type == ActionType.UseItem ? action.Argument : (AssetId)setId;
        return await Run(action, set, action.FindChain(set, relation), new EventSource(sourceId, TriggerType.Action));
    }

    async AlbionTask<bool> AskSheet(EventAction action, ICharacterSheet sheet, ActionRelation? relation)
        => await AskSet(action, sheet.EventSetId, relation)
        || await AskSet(action, sheet.WordSetId, relation);

    async AlbionTask AskPartner(EventAction action, ICharacterSheet partner)
    {
        if (!PlayerConditionMasks.CanAct(partner))
            return;

        action.PartnerReacted = await AskSheet(action, partner, ActionRelation.Self);
    }

    async AlbionTask AskMember(EventAction action, PartyMemberId id, ActionRelation relation)
    {
        // The member may have left in the meantime
        if (TryResolve<IParty>()?[id] == null)
            return;

        var sheet = Resolve<IGameState>().GetSheet(id.ToSheet());
        if (!PlayerConditionMasks.CanAct(sheet))
            return;

        await AskSheet(action, sheet, action.Actor == ActionActor.None ? null : relation);
    }

    async AlbionTask AskMap(EventAction action)
    {
        if (TryResolve<IMapManager>()?.Current?.MapData is not BaseMapData map)
            return;

        var state = Resolve<IGameState>();
        var (x, y) = FindPosition(map.Id);
        var zones = new List<MapEventZone>();
        map.GetZonesOfType(zones, TriggerTypes.Action);

        var active = zones
            .Where(z => z.Node != null && !state.IsChainDisabled(map.Id, map.GetChainForEvent(z.Node.Id)))
            .ToList();

        var here = active.Where(z => !z.Global && z.X == x && z.Y == y).Select(z => z.Node.Id);
        var everywhere = active.Where(z => z.Global).Select(z => z.Node.Id);
        var index = action.FindChain(map.Events, here, null) ?? action.FindChain(map.Events, everywhere, null);
        await Run(action, map, index, new EventSource(map.Id, TriggerType.Action, x, y));
    }

    // Prefer the position of the map event that got us here: the player could be looking at a chest one tile away.
    (int X, int Y) FindPosition(MapId mapId)
    {
        for (var context = Context as EventContext; context != null; context = context.Parent)
            if (context.Source?.AssetId == mapId)
                return (context.Source.X, context.Source.Y);

        var position = TryResolve<IParty>()?.Leader?.GetPosition();
        return position == null ? (0, 0) : ((int)position.Value.X, (int)position.Value.Y);
    }

    async AlbionTask OnExecute(ExecuteEvent e)
    {
        var context = (EventContext)Context;
        var action = context.CurrentAction;
        if (action == null || !_pending.ContainsKey(action))
        {
            Warn($"\"{e}\" was used outside of an action");
            return;
        }

        if (e.Unk1 != 0)
        {
            action.IsForbidden = true;
            return;
        }

        action.IsForbidden = false;
        await Continue(action);

        if (!action.IsSuccessful)
        {
            // The event chain manager moves on to the node after the current one, so put the
            // failure branch (if there is one) behind a placeholder.
            var next = e.Unk8 < context.EventSet.Events.Count ? context.EventSet.Events[e.Unk8] : null;
            context.Node = new EventNode(context.Node?.Id ?? 0, e) { Next = next };
        }
    }

    async AlbionTask OnSignal(SignalEvent e)
    {
        // In the original data all signals are sent by maps, i.e. by nobody in particular.
        var context = Context as EventContext;
        bool fromPartner = context?.EventSet?.Id.Type == AssetType.EventSet
            && TryResolve<IConversationManager>()?.Conversation != null;

        await Perform(new EventAction(ActionType.SignalTarget, 0, new AssetId(AssetType.Unknown, e.SignalId))
        {
            Actor = fromPartner ? ActionActor.Partner : ActionActor.None
        });
    }
}
