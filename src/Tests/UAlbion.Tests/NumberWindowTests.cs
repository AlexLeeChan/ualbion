using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Entities;
using UAlbion.Game.Gui;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>"How many?" (INPUTNR.C): one window for everything, as large as the original's, with every part at its place</summary>
[Collection(GameDataCollection.Name)]
public class NumberWindowTests
{
    readonly HeadlessGame _game = new();
    AlbionTask<int> _answer;

    public NumberWindowTests() => _game.Do(new NewGameEvent(Base.Map.TorontoBegin, 31, 76));

    NumericPromptDialog Ask<T>(T question) where T : IQueryEvent<int>, IEvent
    {
        _answer = _game.Exchange.RaiseQueryA(question, null);
        return _game.Windows.OfType<NumericPromptDialog>().Single();
    }

    static ItemQuantityPromptEvent Things(int max, bool tenths = false) => new(new StringId(Base.SystemText.InvMsg_TakeHowManyItems), (SpriteId)Base.ItemGfx.ItemSprites, 3, max, tenths);

    [GameDataFact]
    public void PlacesOfTheOriginal()
    {
        var window = Ask(Things(11));
        Assert.Equal(new Vector2(200, 92), window.GetSize());
        var layout = ConversationPlayer.Descendants(window).OfType<UiElement>().ToList();
        var inside = layout.OfType<FixedPositionStacker>().Single();
        Assert.True(inside.GetSize() == new Vector2(200 - 14, 92 - 14), $"{inside.GetSize()}");
        Assert.Equal(1, window.Value);

        var frames = layout.OfType<Button>().ToList();
        Assert.Equal(3, frames.Count);
        Assert.All(frames, x => Assert.True(x.DoubleFrame));

        // Slider and button, measured in a picture of the original
        var root = _game.Exchange.Resolve<ILayoutManager>().GetLayout();
        var corner = root.DepthFirstSearch(x => x.Element == window).Last().Extents;
        Rectangle Place(Func<IUiElement, bool> isIt) => root.DepthFirstSearch(x => isIt(x.Element) && x.Ancestors.Any(y => y.Element == window)).Last().Extents;
        Assert.Equal(new Vector2(200, 92), new Vector2(corner.Width, corner.Height));
        Assert.Equal(new Rectangle(corner.X + 47, corner.Y + 49, 106, 14), Place(x => x is Slider));
        Assert.Equal(new Rectangle(corner.X + 74, corner.Y + 67, 52, 13), Place(x => x == frames[2]));
        window.Remove();

        Assert.Equal(149, NumericPromptDialog.GetTextWidth(16)); // Beside the picture of a thing
        Assert.Equal(169, NumericPromptDialog.GetTextWidth(0));
        Assert.Equal(new Vector2(200, 92), Ask(new NumericPromptEvent((TextId)Base.SystemText.MsgBox_EnterNumber, 0, 9999)).GetSize());
    }

    [GameDataFact]
    public void TheButtonsCount()
    {
        var window = Ask(Things(11));
        var buttons = ConversationPlayer.Descendants(window).OfType<Button>().ToList();
        void Click(int i) { foreach (var e in new IEvent[] { new Core.Events.HoverEvent(), new UiLeftClickEvent(), new UiLeftReleaseEvent() }) buttons[i].Receive(e, null); }
        Click(1);
        Click(1);
        Assert.Equal(3, window.Value);
        Click(0);
        Assert.Equal(2, window.Value);
        _game.Do(new RespondEvent(7));
        Assert.Equal(7, window.Value);
        _game.Do(new RespondEvent(10)); // The whole number, as scripts do it
        Assert.Equal(10, window.Value);
        Click(0);
        _game.Do(new RespondEvent(7)); // The slider has changed it, so it begins anew
        Assert.Equal(7, window.Value);
        Click(2);
        Assert.Equal(7, _answer.GetResult());
    }

    [GameDataFact]
    public void EveryQuestionFits()
    {
        Base.SystemText[] questions =
        [
            Base.SystemText.InvMsg_TakeHowManyItems, Base.SystemText.InvMsg_ThrowHowManyItemsAway, Base.SystemText.Shop_BuyHowManyItems, Base.SystemText.Shop_SellHowManyItems,
            Base.SystemText.Gold_TakeHowMuchGold, Base.SystemText.Gold_ThrowHowMuchGoldAway, Base.SystemText.Gold_TakeHowManyRations, Base.SystemText.Gold_ThrowHowManyRationsAway,
            Base.SystemText.MsgBox_EnterNumber, Base.SystemText.MapPopup_WaitForHowManyHours
        ];
        foreach (var language in _game.Exchange.Resolve<IModApplier>().AvailableLanguages.Select(x => x.Id))
        {
            _game.Exchange.Raise(new SetLanguageEvent(language), null);
            foreach (var question in questions)
            {
                var text = _game.Exchange.Resolve<ITextFormatter>().Format((TextId)question);
                int height = UiText.GetHeight(_game.Exchange.Resolve<ITextManager>(), text, NumericPromptDialog.GetTextWidth(16));
                Assert.True(height is > 0 and <= 28, $"{language} {question}: {height}");
            }
        }
    }
}
