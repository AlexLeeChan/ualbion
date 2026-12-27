using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Questions with yes and no, or with answers of their own. Works with the real texts.</summary>
[Collection(GameDataCollection.Name)]
public class QuestionTests
{
    static string[] Buttons(HeadlessGame game, StringId text)
    {
        _ = game.Exchange.RaiseQueryA(new YesNoPromptEvent(text), null);
        game.Run(0.2f);
        return ConversationPlayer.Descendants(game.Windows.Last()).OfType<Button>()
            .Select(b => string.Join(" ", ConversationPlayer.Descendants(b).OfType<UiTextBlock>().Select(x => x.Block.Text)).Trim())
            .ToArray();
    }

    /// <summary>The fighter in Jirinaar asks "close-range or long-range?", and "yes" is no answer to that</summary>
    [GameDataFact]
    public void QuestionsHaveTheirOwnAnswers()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.JirinaarCombatTrainer 7 20");
        game.Run(0.5f);
        MapId map = Base.Map.JirinaarCombatTrainer;
        var answers = Buttons(game, new StringId(map.ToMapText(), 161));
        Assert.Equal(2, answers.Length);
        Assert.Contains("lose", answers[0]);
        Assert.Contains("ong", answers[1]);

        game.Exchange.Raise(new RespondEvent(2), null);
        MapId town = Base.Map.Jirinaar;
        var usual = Buttons(game, new StringId(town.ToMapText(), 27));
        Assert.Equal([game.Assets.LoadStringSafe((TextId)Base.SystemText.MsgBox_Yes), game.Assets.LoadStringSafe((TextId)Base.SystemText.MsgBox_No)], usual);
    }
}
