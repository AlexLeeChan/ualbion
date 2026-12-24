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
}
