using System.Linq;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game;
using UAlbion.Game.Events;
using UAlbion.Game.Text;
using Xunit;

namespace UAlbion.Tests;

/// <summary>Whom a text means by "his" when it doesn't name anybody. Works with the real texts.</summary>
[Collection(GameDataCollection.Name)]
public class ChosenPersonTests
{
    static string Read(IText text) => string.Concat(text.GetBlocks().Select(x => x.Text));

    /// <summary>When the party leaves for Gratogel, a text says "his" of Tom without choosing him. The mark itself could be read there</summary>
    [GameDataFact]
    public void HisIsWhoeverWasChosenLast()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Do("add_party_member PartyMember.Sira 0 0");
        var tf = game.Exchange.Resolve<ITextFormatter>();
        MapId map = Base.Map.Nakiridaani;
        IText Harbour() => tf.Format(new StringId(map.ToMapText(), 84));

        string his = $" {game.Assets.LoadStringSafe(Base.SystemText.Meta_His)} ", her = $" {game.Assets.LoadStringSafe(Base.SystemText.Meta_Her)} ";
        var first = Harbour();
        Assert.Contains(his, Read(first)); // Nobody has been named yet, so it is the leader

        game.Do("set_party_leader PartyMember.Sira 0 0");
        Assert.Contains("Sira", Read(tf.Format("{LEAD}{NAME}")));
        game.Do("set_party_leader PartyMember.Tom 0 0");
        Assert.Contains(her, Read(Harbour()));
        Assert.Contains(his, Read(first)); // Still the same when it is drawn again

        Assert.Contains("Tom", Read(tf.Format("{LEAD}{NAME}")));
        Assert.Contains(his, Read(Harbour()));
    }

    /// <summary>
    /// A name in the middle of a text without choosing anybody: like the original, whoever was chosen last. The mark itself could be read
    /// there. The one text that had this, the Colonel's when Tom comes back, was meant to have another mark (OriginalTextFaults)
    /// </summary>
    [GameDataFact]
    public void ANameWithoutAPersonIsWhoeverWasChosenLast()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Do("add_party_member PartyMember.Sira 0 0");
        var tf = game.Exchange.Resolve<ITextFormatter>();
        IText Text() => tf.Format("Somebody calls {NAME} from afar.");
        Assert.Contains("Tom", Read(Text())); // Nobody has been named yet, so it is the leader

        game.Do("set_party_leader PartyMember.Sira 0 0");
        Assert.Contains("Sira", Read(tf.Format("{LEAD}{NAME}")));
        game.Do("set_party_leader PartyMember.Tom 0 0");
        Assert.Contains("Sira", Read(Text()));
        Assert.DoesNotContain("{", Read(Text()));
    }

    /// <summary>Light that intoxicates Tom, and Rainer is lucky a moment later: the message at the bottom changed to "Rainer is intoxicated!"</summary>
    [GameDataFact]
    public void AMessageKeepsItsPerson()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Do("add_party_member PartyMember.Rainer 0 0");
        game.Do("change_status PartyMember.Tom Intoxicated SetToMaximum");
        var message = game.Observer.Messages.Last();
        game.Exchange.Raise(new SetContextEvent(ContextType.Subject, (PartyMemberId)Base.PartyMember.Rainer), null);
        Assert.Contains("Tom", Read(message));
        Assert.DoesNotContain("Rainer", Read(message));
    }

    /// <summary>The same for whoever was hit: a message of a fight is still there when the next one is struck</summary>
    [GameDataFact]
    public void AMessageKeepsItsVictim()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Do("add_party_member PartyMember.Rainer 0 0");
        void Hit(Base.PartyMember who) => game.Exchange.Raise(new SetContextEvent(ContextType.Victim, (PartyMemberId)who), null);
        Hit(Base.PartyMember.Tom);
        var message = game.Exchange.Resolve<ITextFormatter>().Format("{VICT}{NAME}");
        Hit(Base.PartyMember.Rainer);
        Assert.Equal("Tom", Read(message));
        Assert.Equal("Rainer", Read(game.Exchange.Resolve<ITextFormatter>().Format("{VICT}{NAME}")));
    }

    /// <summary>Whoever was chosen in another game is forgotten</summary>
    [GameDataFact]
    public void AnotherGameBeginsWithNobody()
    {
        var game = new HeadlessGame(true);
        game.Do("new_game Map.TorontoBegin 31 76");
        game.Do("add_party_member PartyMember.Sira 0 0");
        game.Do("set_party_leader PartyMember.Sira 0 0");
        var tf = game.Exchange.Resolve<ITextFormatter>();
        Assert.Contains("Sira", Read(tf.Format("{LEAD}{NAME}")));
        game.Do("new_game Map.TorontoBegin 31 76");
        Assert.Contains("Tom", Read(tf.Format("{NAME}")));
    }
}
