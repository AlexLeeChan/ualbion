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
/// The leader is replaced as soon as he loses consciousness, but being paralysed, asleep, insane, panicking or
/// on the run only disqualifies him after a trap or a fight. During a fight nothing happens: the battle has its
/// own rules for defeat, and the question is asked when it is over.
/// </summary>
public class LeaderSelector : GameComponent
{
    AlbionTaskCore _pending;
    bool _isFighting;

    public LeaderSelector()
    {
        AfterAsync<DataChangeEvent>(_ => Check(PlayerConditions.Unconscious));
        AfterAsync<ChangeStatusEvent>(_ => Check(PlayerConditions.Unconscious));
        AfterAsync<TrapEvent>(_ => Check(PlayerConditionMasks.CannotLead));
        AfterAsync<SetSceneEvent>(OnSceneChanged);
        AfterAsync<HourElapsedEvent>(_ => Check(PlayerConditions.Unconscious));
        OnAsync<SelectLeaderEvent>(_ => Select());
        On<LoadGameEvent>(_ => Reset());
        On<NewGameEvent>(_ => Reset());
    }

    void Reset()
    {
        _pending = null;
        _isFighting = false;
    }

    AlbionTask OnSceneChanged(SetSceneEvent e)
    {
        if (e.SceneId == SceneId.Combat)
            _isFighting = true;

        if (!_isFighting || e.SceneId is not (SceneId.World2D or SceneId.World3D))
            return AlbionTask.CompletedTask;

        _isFighting = false;
        return Check(PlayerConditionMasks.CannotLead);
    }

    bool IsOnMap => !_isFighting && TryResolve<ISceneManager>()?.ActiveSceneId is SceneId.World2D or SceneId.World3D or SceneId.Inventory;

    AlbionTask Check(PlayerConditions conditions)
    {
        if (_pending != null)
            return _pending.UntypedTask;

        var state = TryResolve<IGameState>();
        var leader = state?.Loaded == true ? state.Party?.Leader : null;
        if (leader == null || !IsOnMap)
            return AlbionTask.CompletedTask;

        var sheet = state.GetSheet(leader.Id.ToSheet());
        return (sheet.Combat.Conditions & conditions) == 0
            ? AlbionTask.CompletedTask
            : Select();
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
        var state = Resolve<IGameState>();
        var candidates = state.Party.StatusBarOrder
            .Select(x => x.Id)
            .Where(x => PlayerConditionMasks.CanLead(state.GetSheet(x.ToSheet())))
            .ToArray();

        if (candidates.Length == 0)
        {
            await RaiseA(new GameOverEvent());
            return;
        }

        await WithFrozenClock(candidates, async members =>
        {
            var prompt = new PartyMemberPromptEvent((TextId)Base.SystemText.PartySelect_WhoShouldLeadThePartyNow, members) { IsMandatory = true };
            var id = await RaiseQueryA(prompt);
            if (!id.IsNone)
                Raise(new SetPartyLeaderEvent(id, 0, 0));
        });
    }
}
