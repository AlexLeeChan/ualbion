using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.MapEvents;
using Xunit;

namespace UAlbion.Formats.Tests;

public class EventActionTests
{
    static ActionEvent Chain(byte block, int argument, byte relations = 1, ActionType type = ActionType.EquipItem)
        => new(type, block, new AssetId(AssetType.Unknown, argument), relations);

    static ushort? Find(byte block, int argument, ActionRelation? relation, params ActionEvent[] chains)
    {
        List<EventNode> events = [.. chains.Select((x, i) => new EventNode((ushort)i, x))];
        var action = new EventAction(ActionType.EquipItem, block, new AssetId(AssetType.Unknown, argument));
        return action.FindChain(events, events.Select(x => x.Id).Append((ushort)0xffff), relation);
    }

    [Fact]
    public void ExactMatchWinsTest() => Assert.Equal((ushort)2, Find(8, 20, null, Chain(255, 32000), Chain(255, 20), Chain(8, 20), Chain(8, 32000)));

    [Fact]
    public void WildcardsTest()
    {
        Assert.Equal((ushort)0, Find(8, 20, null, Chain(255, 20)));
        Assert.Equal((ushort)0, Find(8, 20, null, Chain(8, 32000)));
        Assert.Equal((ushort)0, Find(8, 20, null, Chain(255, 32000)));
        Assert.Null(Find(8, 20, null, Chain(8, 21), Chain(9, 20), Chain(255, 21), Chain(9, 32000)));
    }

    [Fact]
    public void OneWildcardBeatsTwoTest()
    {
        Assert.Equal((ushort)0, Find(8, 20, null, Chain(255, 20), Chain(255, 32000)));
        Assert.Equal((ushort)1, Find(8, 20, null, Chain(255, 32000), Chain(8, 32000)));
        Assert.Equal((ushort)1, Find(8, 20, null, Chain(255, 20), Chain(8, 32000))); // The later one
    }

    [Fact]
    public void RelationTest()
    {
        Assert.Null(Find(8, 20, ActionRelation.Self, Chain(8, 20, relations: 2)));
        Assert.Equal((ushort)0, Find(8, 20, ActionRelation.Friend, Chain(8, 20, relations: 2)));
        Assert.Equal((ushort)0, Find(8, 20, null, Chain(8, 20, relations: 2)));
    }

    [Fact]
    public void OtherTypesDontMatchTest() => Assert.Null(Find(8, 20, null, Chain(8, 20, type: ActionType.UseItem)));
}
