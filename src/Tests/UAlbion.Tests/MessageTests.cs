using System.Linq;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Status;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>The messages in the bar at the bottom of the screen. Works with the real data.</summary>
[Collection(GameDataCollection.Name)]
public class MessageTests
{
    /// <summary>They vanish after a while, otherwise "Tom is carrying too much" is still there when he has long since thrown something away</summary>
    [GameDataFact]
    public void AMessageVanishes()
    {
        var game = new HeadlessGame(true);
        var bar = new StatusBar();
        game.Exchange.Attach(bar);
        game.Run(0.1f);
        bool isThere(string word) => ConversationPlayer.Descendants(bar).OfType<UiTextBlock>().Any(x => x.ToString().Contains(word));

        game.Exchange.Raise(new DescriptionTextEvent(new LiteralText("First")), null);
        game.Run(6);
        Assert.True(isThere("First"));

        game.Exchange.Raise(new DescriptionTextEvent(new LiteralText("Second")), null); // Has its own time
        game.Run(6);
        Assert.False(isThere("First"));
        Assert.True(isThere("Second"));
        game.Run(5);
        Assert.False(isThere("Second"));

        game.Exchange.Raise(new DescriptionTextEvent(new LiteralText("Third")), null);
        game.Run(1);
        Assert.True(isThere("Third"));
    }

    /// <summary>Whoever carries too much is told so whenever the party tries to walk, and not only once</summary>
    [GameDataTheory]
    [InlineData("Map.HunterClan 60 31", "party_move 1 0")]
    [InlineData("Map.HunterClanCellar 8 5", "party_move_3d 0 1")]
    public void TooMuchWeightIsAlwaysExplained(string place, string step)
    {
        var game = new HeadlessGame(true);
        game.Do("new_game " + place);
        game.Do("change_item PartyMember.Tom Item.Sword AddAmount 20");
        game.Do("change_item PartyMember.Tom Item.BigBattleAxe AddAmount 20");
        game.Run(1);
        var position = game.Party.Leader.GetPosition();
        for (int i = 0; i < 2; i++)
        {
            game.Observer.Texts.Clear();
            game.Exchange.Raise(Api.Eventing.Event.Parse(step, out _), null);
            game.Run(0.2f);
            Assert.NotEmpty(game.Observer.Texts);
            Assert.Equal(position, game.Party.Leader.GetPosition());
        }
    }
}
