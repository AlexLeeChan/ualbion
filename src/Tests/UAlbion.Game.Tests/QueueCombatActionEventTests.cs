using System.Linq;
using UAlbion.Formats.Ids;
using UAlbion.Game.Combat;
using Xunit;

namespace UAlbion.Game.Tests;

public class QueueCombatActionEventTests
{
    [Fact]
    public void Event_Round_Trips_Actor_Action_And_Target()
    {
        var evt = new QueueCombatActionEvent(new SheetId(UAlbion.Config.AssetType.PartySheet, 5), CombatAction.Melee, 23);
        Assert.Equal(new SheetId(UAlbion.Config.AssetType.PartySheet, 5), evt.Actor);
        Assert.Equal(CombatAction.Melee, evt.Action);
        Assert.Equal(23, evt.TargetTile);
    }

    [Fact]
    public void Default_Target_Tile_Is_Minus_One_For_Untargeted_Actions()
    {
        var evt = new QueueCombatActionEvent(new SheetId(UAlbion.Config.AssetType.PartySheet, 1), CombatAction.Retreat, -1);
        Assert.Equal(-1, evt.TargetTile);
    }

    [Fact]
    public void CombatAction_Values_Match_The_Pictures()
    {
        // The small pictures on the tactical map are in this order
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], new[]
        {
            CombatAction.None, CombatAction.Move, CombatAction.Melee, CombatAction.Ranged,
            CombatAction.Retreat, CombatAction.CastSpell, CombatAction.UseItem
        }.Select(x => (int)x));
    }
}
