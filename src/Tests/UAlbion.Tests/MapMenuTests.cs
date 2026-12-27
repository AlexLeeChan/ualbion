using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Scenes;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>What is chosen in the menu of the right button takes as long as its events. Works with the real maps.</summary>
[Collection(GameDataCollection.Name)]
public class MapMenuTests
{
    static HeadlessGame Play(string place)
    {
        var game = new HeadlessGame(true);
        game.Exchange.Attach(new ContextMenu());
        game.Do("new_game " + place);
        game.Run(0.5f);
        game.Exchange.Raise(new CloseWindowEvent(), null); // The text at the start of the game
        game.Run(0.5f);
        Assert.True(game.Exchange.Resolve<IClock>().IsRunning);
        return game;
    }

    /// <summary>The menu with one entry, and a click on it</summary>
    internal static void Choose(HeadlessGame game, IEvent deed)
    {
        var menu = (ContextMenu)game.Exchange.EnumerateRecipients(typeof(ContextMenuEvent)).Single(x => x is ContextMenu);
        game.Exchange.Raise(new ContextMenuEvent(default, new LiteralText("Menu"), [new ContextMenuOption(new LiteralText("Deed"), deed, ContextMenuGroup.Actions)]), null);
        var button = ConversationPlayer.Descendants(menu).OfType<Button>().Single();
        button.Receive(new HoverEvent(), null);
        button.Receive(new UiLeftClickEvent(), null);
        button.Receive(new UiLeftReleaseEvent(), null);
    }

    static void AssertTimeStandsStill(HeadlessGame game)
    {
        var time = game.State.Time;
        game.Run(4);
        Assert.False(game.Exchange.Resolve<IClock>().IsRunning);
        Assert.Equal(time, game.State.Time);
    }

    /// <summary>While the party looks into a chest no time passes and nobody moves, in a room and in a dungeon</summary>
    [GameDataTheory]
    [InlineData("Map.TorontoBegin 30 77", 28, 76)]
    [InlineData("Map.HunterClanCellar 10 10", 10, 11)]
    public void TimeStandsStillAtAChest(string place, int x, int y)
    {
        var game = Play(place);
        Choose(game, new TriggerMapTileEvent(TriggerType.Manipulate, x, y));
        Assert.Equal(SceneId.Inventory, game.Scene);
        AssertTimeStandsStill(game);

        for (int i = 0; i < 5 && game.Scene == SceneId.Inventory; i++)
        {
            game.Exchange.Raise(new CloseWindowEvent(), null); // The text about the chest
            game.Exchange.Raise(new InventoryCloseEvent(), null);
            game.Run(0.5f);
        }

        Assert.NotEqual(SceneId.Inventory, game.Scene);
        Assert.True(game.Exchange.Resolve<IClock>().IsRunning);
        Assert.Empty(game.Observer.Errors);
    }

    /// <summary>The same while somebody in a town says his only sentence</summary>
    [GameDataFact]
    public void TimeStandsStillWhileSomebodySpeaks()
    {
        var game = Play("Map.Jirinaar 60 16");
        Choose(game, new TalkTo3DEvent(6));
        AssertTimeStandsStill(game);
        Assert.Single(ConversationPlayer.Descendants((Component)game.Exchange.Resolve<IConversationManager>()).OfType<TextDialog>());

        game.Exchange.Raise(new DismissMessageEvent(), null);
        game.Run(0.5f);
        Assert.True(game.Exchange.Resolve<IClock>().IsRunning);
    }
}
