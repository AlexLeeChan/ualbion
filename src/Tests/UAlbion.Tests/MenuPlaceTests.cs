using System.Linq;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Formats.Config;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

[Collection(GameDataCollection.Name)]
public class MenuPlaceTests
{
    /// <summary>
    /// The original pushes a menu into the screen (Do_PUM) and above the line with the texts at the bottom right. Here it once hung upwards
    /// from the pointer when there was no room below, and then its title could lie above the edge of the screen.
    /// </summary>
    [GameDataFact]
    public void AMenuLiesOnTheScreenAsAWholeTest()
    {
        var game = new HeadlessGame();
        var menu = new ContextMenu();
        game.Exchange.Attach(menu);
        var options = Enumerable.Range(0, 12).Select(x => new ContextMenuOption(new LiteralText("Something " + x), null, ContextMenuGroup.Actions)).ToList();

        Rectangle Open(int x, int y, int count)
        {
            game.Exchange.Raise(new ContextMenuEvent(new Vector2(x, y), new LiteralText("Menu"), options.Take(count).ToList()), null);
            var layout = game.Exchange.Resolve<ILayoutManager>().GetLayout();
            var place = layout.DepthFirstSearch(e => e.Element is DialogFrame).First().Extents;
            game.Exchange.Raise(new CloseWindowEvent(), null);
            return place;
        }

        var free = Open(50, 30, 3); // Room enough: it begins at the pointer
        Assert.Equal((50, 30), (free.X, free.Y));

        foreach (int count in new[] { 1, 3, 8, 12 })
        {
            for (int x = 0; x <= 359; x += 10)
            {
                for (int y = 0; y <= 239; y += 10)
                {
                    var place = Open(x, y, count);
                    string where = $"{count} lines at ({x}, {y}): {place}";
                    Assert.True(place.X >= 0 && place.Y >= 0 && place.Right <= 360 && place.Bottom <= 240, where);
                    if (place.Right >= 181) // The texts of the status bar stay free
                        Assert.True(place.Bottom < 195, where);
                    if (y + place.Height < 195) // It is not moved without need
                        Assert.Equal(y, place.Y);
                    if (x + place.Width <= 360)
                        Assert.Equal(x, place.X);
                }
            }
        }
    }
}
