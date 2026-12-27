using System;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;

namespace UAlbion.Game.State;

/// <summary>
/// When the leader of the party goes down, the player has to choose who takes over. When there is nobody left
/// who could, the game is over.
///
/// The leader is replaced as soon as his last life point is gone, but being paralysed, asleep, insane, panicking or
/// on the run only disqualifies him after a trap and when a fight is over. During the fight he is also replaced
/// when he panics or goes insane, but not while he sleeps or is paralysed. The battle itself decides when it is
/// lost, so during a fight having nobody left isn't the end yet.
///
/// Losing consciousness by the word of an event only is something else (Set_condition): whoever has life left goes on leading. In
/// the desert of Umajo all six can lie unconscious for two days that way, while they walk and rest as always.
/// </summary>
public class LeaderSelector : GameComponent
{
    const PlayerConditions CannotLeadInFight =
        PlayerConditions.Unconscious | PlayerConditions.Insane | PlayerConditions.Panicking;

    AlbionTaskCore _pending;

    public LeaderSelector()
    {
        AfterAsync<DataChangeEvent>(_ => Check());
        AfterAsync<TrapEvent>(_ => Check(PlayerConditionMasks.CannotLead));
        AfterAsync<HourElapsedEvent>(_ => Check());
        OnAsync<CheckLeaderEvent>(_ => Check(IsFighting ? CannotLeadInFight : PlayerConditionMasks.CannotLead, true));
        OnAsync<SelectLeaderEvent>(_ => Select());
        On<SessionEndingEvent>(_ => _pending = null);
    }

    SceneId? Scene => TryResolve<ISceneManager>()?.ActiveSceneId;
    bool IsFighting => Scene == SceneId.Combat;
    bool IsOnMap => Scene is SceneId.World2D or SceneId.World3D or SceneId.Inventory;

    /// <summary>Has he lost his last life point?</summary>
    static bool HasFallen(ICharacterSheet sheet) =>
        sheet.Combat.LifePoints.Current == 0 && (sheet.Combat.Conditions & PlayerConditions.Unconscious) != 0;

    AlbionTask Check() => CheckIf(HasFallen, false);
    AlbionTask Check(PlayerConditions conditions, bool evenInFight = false) => CheckIf(x => (x.Combat.Conditions & conditions) != 0, evenInFight);
    AlbionTask CheckIf(Func<ICharacterSheet, bool> isUnable, bool evenInFight)
    {
        if (_pending != null)
            return _pending.UntypedTask;

        var state = TryResolve<IGameState>();
        var leader = state?.Loaded == true ? state.Party?.Leader : null;
        if (leader == null || !(IsOnMap || evenInFight && IsFighting))
            return AlbionTask.CompletedTask;

        return isUnable(state.GetSheet(leader.Id.ToSheet())) ? Select() : AlbionTask.CompletedTask;
    }

    async AlbionTask Select()
    {
        if (_pending != null)
        {
            await _pending.UntypedTask;
            return;
        }

        var pending = _pending = new AlbionTaskCore("LeaderSelector.Select");
        await SelectInner();

        if (_pending == pending)
            _pending = null;
        pending.Complete();
    }

    async AlbionTask SelectInner()
    {
        // While the question was open the one who was chosen can have fallen as well, e.g. when all of them are poisoned
        while (await SelectOnce() && Resolve<IGameState>() is { Loaded: true, Party.Leader: { } leader } state
            && HasFallen(state.GetSheet(leader.Id.ToSheet())))
        {
        }
    }

    /// <summary>False if nobody was chosen</summary>
    async AlbionTask<bool> SelectOnce()
    {
        var state = Resolve<IGameState>();
        var candidates = state.Party.StatusBarOrder
            .Select(x => x.Id)
            .Where(x => PlayerConditionMasks.CanLead(state.GetSheet(x.ToSheet())))
            .ToArray();

        if (candidates.Length == 0)
        {
            if (!IsFighting)
                await RaiseA(new GameOverEvent());
            return false;
        }

        bool isChosen = false;
        await WithFrozenClock(candidates, async members =>
        {
            var prompt = new PartyMemberPromptEvent((TextId)Base.SystemText.PartySelect_WhoShouldLeadThePartyNow, members) { IsMandatory = true };
            var id = await RaiseQueryA(prompt);
            if (id.IsNone)
                return;

            Raise(new SetPartyLeaderEvent(id, 0, 0));
            isChosen = true;
        });

        return isChosen;
    }
}
