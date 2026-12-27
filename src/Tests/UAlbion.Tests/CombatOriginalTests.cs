using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using Xunit;

namespace UAlbion.Tests;

/// <summary>
/// The original never starts its random numbers anew, so the same fight always goes the same way. These were played in
/// DOSBox and written down. With the same random numbers they have to go the same way here: that is only possible when
/// everything that is rolled is rolled in the same order and means the same.
/// </summary>
[Collection(GameDataCollection.Name)]
public class CombatOriginalTests
{
    /// <summary>The generator of the C library that the original was built with</summary>
    sealed class OriginalRandom : ServiceComponent<IRandom>, IRandom
    {
        uint _state = 1;
        public int Generate(int max) => Next() % max;
        int Next()
        {
            _state = unchecked(_state * 1103515245 + 12345);
            return (int)(_state >> 16) & 0x7fff;
        }

        /// <summary>How many numbers have been used up before the fight</summary>
        public void StartAt(int count)
        {
            for (_state = 1; count > 0; count--)
                Next();
        }
    }

    // Tom and Drirr with a sword and 200 extra life points against two sand divers. Drirr has no order. Written down are
    // the life points that were lost, in the order it happened.

    /// <summary>Tom attacks the first one all the time.</summary>
    static readonly string[] FirstFight =
    [
        "Tom 17, Sanddiver1 7",
        "Drirr 24, Tom 26",
        "Drirr 18, Tom 27",
        "Drirr 26, Tom 31, Sanddiver1 8",
        "Drirr 27, Tom 29, Sanddiver1 8",
        "Drirr 26, Tom 23",
        "Tom 31",
        "Tom 17"
    ];

    /// <summary>Tom also does nothing for two rounds.</summary>
    static readonly string[] SecondFight =
    [
        "Tom 17",
        "Tom 26, Tom 19",
        "Tom 16, Sanddiver1 6",
        "Tom 22, Tom 22",
        "Tom 29, Tom 19"
    ];

    sealed class Fight
    {
        readonly HeadlessGame _game;
        readonly OriginalRandom _random = new();
        readonly List<string> _losses = [];

        public Fight()
        {
            _game = new HeadlessGame(random: _random);
            _game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));
            _game.Do("add_party_member PartyMember.Drirr");
            foreach (var id in new SheetId[] { Base.PartySheet.Tom, Base.PartySheet.Drirr })
            {
                var sheet = (CharacterSheet)_game.State.GetSheet(id);
                sheet.Inventory.RightHand.Set(Base.Item.Sword, 1);
                sheet.Combat.LifePoints.Max += 200;
                sheet.Combat.LifePoints.Current = sheet.Combat.LifePoints.Max;
                _game.Exchange.Raise(new InventoryChangedEvent(new Formats.Assets.Inv.InventoryId(id)), null);
            }

            _game.Exchange.Attach(new Listener(x =>
            {
                _losses.Add($"{x.Victim.ToString().Split('.')[1]} {x.Amount}");
                _random.Generate(1); // The original also rolls the volume of the sound, not only its pitch (see CombatAudio)
            }));
        }

        sealed class Listener : Component
        {
            public Listener(Action<CombatHitEvent> action) => On(action);
        }

        void Wait(Func<bool> until)
        {
            for (int i = 0; i < 2000 && !until(); i++)
            {
                _game.Exchange.Raise(new Core.Events.EngineUpdateEvent(0.5f), null);
                for (int frame = 0; frame < 30; frame++)
                    _game.Exchange.Raise(new Core.Events.PostEngineUpdateEvent(), null);
                if (_game.IsAskingForLeader)
                    _game.Exchange.Raise(new RespondEvent(1), null);
            }
        }

        /// <param name="numbersBefore">How many random numbers were used up before the first round</param>
        /// <param name="roundsWithoutOrder">Tom gets his order after so many rounds</param>
        /// <param name="rounds">How many rounds to play</param>
        public List<string> Play(int numbersBefore, int roundsWithoutOrder, int rounds)
        {
            _game.Exchange.RaiseA(new EncounterEvent(Base.MonsterGroup.TwoSanddiver1, Base.CombatBackground.Desert), null);
            var battle = ConversationPlayer.Descendants((Component)_game.Exchange.Resolve<Game.State.ISceneManager>().ActiveScene).OfType<Battle>().Single();
            _random.StartAt(numbersBefore);

            var result = new List<string>();
            for (int round = 0; round < rounds; round++)
            {
                if (round == roundsWithoutOrder)
                    _game.Exchange.Raise(new QueueCombatActionEvent(Base.PartySheet.Tom, CombatAction.Melee, 14), null);

                _losses.Clear();
                var task = _game.Exchange.RaiseA(new BeginCombatRoundEvent(), null);
                Wait(() => task.IsCompleted);
                result.Add(string.Join(", ", _losses));
            }

            Assert.Equal(14, Enumerable.Range(0, 30).First(x => battle.GetTile(x) != null)); // Nobody was killed
            return result;
        }
    }

    [GameDataFact]
    public void TheSameFightsAsInDosBoxTest()
    {
        Assert.Equal(FirstFight, new Fight().Play(13552, 0, FirstFight.Length));
        Assert.Equal(SecondFight, new Fight().Play(13305, 2, SecondFight.Length));
    }
}
