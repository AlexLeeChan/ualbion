using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State;
using Xunit;

namespace UAlbion.Tests;

/// <summary>A small party in the wilderness, where one can sleep</summary>
sealed class WildernessPlayer
{
    public HeadlessGame Game { get; }
    public Dice Dice { get; } = new();
    public List<LifePointsChangedEvent> Numbers { get; } = [];
    public bool HasSeenThePicture { get; private set; }

    public WildernessPlayer(params string[] others)
    {
        Game = new HeadlessGame(random: Dice);
        Game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
        foreach (var name in others)
            Game.Do("add_party_member PartyMember." + name);
        Game.Do(new LoadMapEvent(Base.Map.Nakiridaani));
        foreach (var name in others.Append("Tom"))
        {
            Change(name, x =>
            {
                foreach (var attribute in x.Attributes.Enumerate())
                    attribute.Current = 0;
                (x.Combat.LifePoints.Current, x.Combat.LifePoints.Max, x.Combat.Conditions) = (10, 100, 0);
                x.Inventory.Rations.Amount = 0;
            });
        }

        Game.Exchange.Attach(new AdHocComponent("numbers", x => x.On<LifePointsChangedEvent>(Numbers.Add)));
        Game.Exchange.Attach(new AdHocComponent("picture", x => x.On<ShowMessageEvent>(_ =>
            HasSeenThePicture |= IsPictureShown)));
    }

    public bool IsPictureShown => Game.Exchange.AllSubscribers.OfType<UiFixedPositionElement>().Any(x => x.ToString().Contains("PartyResting", StringComparison.Ordinal));
    public CharacterSheet this[string name] => (CharacterSheet)Game.State.GetSheet(Enum.Parse<Base.PartySheet>(name));
    public int Life(string name) => this[name].Combat.LifePoints.Current;
    public int Food(string name) => this[name].Inventory.Rations.Amount;
    public PlayerConditions Conditions(string name) => this[name].Combat.Conditions;
    public IPlayer Member(string name) => Game.Party.StatusBarOrder.Single(x => x.Id.ToSheet() == this[name].Id);

    public void Change(string name, Action<CharacterSheet> change)
    {
        change(this[name]);
        Game.Exchange.Raise(new InventoryChangedEvent(new InventoryId(this[name].Id)), null);
    }

    public void SetTime(int hour, int minute = 0) => Game.Do(new SetTimeEvent { Time = Game.State.Time.Date.AddHours(hour).AddMinutes(minute) });

    /// <summary>Raise an event and answer the question that comes with it</summary>
    public void Answer(IEvent e, int answer)
    {
        var task = Game.Exchange.RaiseA(e, null);
        Game.Exchange.Raise(new RespondEvent(answer), null);
        Game.Exchange.Raise(new CloseWindowEvent(), null); // The question for a number has to be confirmed
        Game.Finish(() => task.IsCompleted, e.ToString());
    }

    /// <summary>Make camp in the wilderness, somewhere without monsters</summary>
    public void Camp()
    {
        for (int i = 0; i < 96; i++)
            Game.Do(new UAlbion.Formats.ScriptEvents.NpcOffEvent((byte)i));
        for (int i = 0; i < 3; i++) // Nobody wants to sleep again after less than three hours
            Game.State.Receive(HourElapsedEvent.Instance, null);
        int before = Game.State.HoursSinceResting;
        Answer(new RestEvent(), 2); // Really? No
        Assert.Equal(before, Game.State.HoursSinceResting);
        Game.Do(new RestEvent()); // Yes
    }

    /// <summary>An hour goes by while the party is walking around</summary>
    public void Hour()
    {
        Game.Do(new SetTimeEvent { Time = Game.State.Time.AddHours(1) });
        Game.Exchange.Raise(HourElapsedEvent.Instance, null);
        Finish();
    }

    public void Hours(int count) { for (int i = 0; i < count; i++) Hour(); }
    void Finish() { for (int i = 0; i < 5; i++) Game.Do(new DismissMessageEvent()); }
    public List<string> Messages => Game.Observer.Seen.OfType<ShowMessageEvent>().Select(x => x.Text?.ToString() ?? x.TextId.ToString()).ToList();
    public int CountMessages(Base.SystemText text) => Game.Observer.Seen.OfType<ShowMessageEvent>().Count(x => x.TextId == (TextId)text);
    public void UseOriginalFaults() => V.User.Gameplay.OriginalFaults.Write(Game.Exchange.Resolve<ISettings>(), true);
}
