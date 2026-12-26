using System;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;

namespace UAlbion.Game.State;

/// <summary>
/// What an hour does to the party. Nothing heals by itself. Poison takes a few life points, and whoever doesn't sleep gets
/// tired after a day and exhausted after two, which costs him a lot of his strength and later his life.
/// </summary>
public class StatusConditionTicker : GameComponent
{
    const int HoursUntilTired = 24;
    const int HoursUntilExhausted = 48;
    const int MaxPoisonDamage = 5;
    readonly Func<bool> _growsTired;

    /// <param name="growsTired">Not while time is skipped</param>
    public StatusConditionTicker(Func<bool> growsTired) => _growsTired = growsTired;

    /// <summary>Called when the hours since the last night have been counted</summary>
    public void OnHour()
    {
        if (TryResolve<IParty>() is not { } party || TryResolve<IGameState>() is not { } state)
            return;

        var random = Resolve<IRandom>();
        foreach (var x in party.StatusBarOrder.Where(x => Has(x, PlayerConditions.Poisoned) && !Has(x, PlayerConditions.Unconscious)).ToList())
            Hurt(x, Math.Max(1, random.Generate(MaxPoisonDamage + 1))); // So 1 comes up twice as often

        // The hours count in a scene as well, but only afterwards anybody notices
        if (_growsTired() && state.Time.Hour % 2 == 1 && !TryResolve<IEventManager>().IsInScript())
            CheckTiredness(party, state.HoursSinceResting);
    }

    void CheckTiredness(IParty party, int hours)
    {
        if (hours <= HoursUntilTired)
            return;

        if (hours <= HoursUntilExhausted)
        {
            Tell(Base.SystemText.Misc_EveryoneIsGettingTired);
            return;
        }

        bool isNew = false;
        foreach (var x in party.StatusBarOrder.Where(x => !Has(x, PlayerConditions.Unconscious)).ToList())
        {
            if (Has(x, PlayerConditions.Exhausted))
            {
                Hurt(x, x.Effective.Combat.LifePoints.Current / 10);
                continue;
            }

            isNew = true;
            Raise(new ChangeStatusEvent(x.Id, PlayerCondition.Exhausted, NumericOperation.SetToMaximum)); // See SheetApplier
        }

        if (isNew)
            Tell(Base.SystemText.Misc_EverybodyIsExhausted);
    }

    static bool Has(IPlayer x, PlayerConditions condition) => (x.Effective.Combat.Conditions & condition) != 0;

    void Hurt(IPlayer x, int points)
    {
        if (points > 0)
            Raise(new DataChangeEvent(x.Id, ChangeProperty.Health, NumericOperation.SubtractAmount, (ushort)points));
    }

    void Tell(Base.SystemText text) => _ = WithFrozenClock(this, async x => await x.RaiseA(new ShowMessageEvent(text)));
}
