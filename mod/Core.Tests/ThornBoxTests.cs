using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in play (instance 0, Corruption at (4802,550)): move_to, explore and mine_area all failed "unreachable: searched 1
/// nodes": the body stood in a thicket of thorny bushes, every move out touched one. Any pickaxe hit breaks thorns, so
/// the walk mines its way out; without a pickaxe it stays boxed in.
/// </summary>
public class ThornBoxTests
{
    private static readonly string[] Rows =
    {
        "..........................",
        "........t...t.............",
        ".......tt..ttt............",
        ".......tt.S.tt...........G",
        "##########################",
    };

    [Fact]
    public void BoxedInByThorns_MinesOutWithAPickaxe_OnlyThen()
    {
        var (g, m) = ArrayTileGrid.Parse(Rows);
        var pick = JumpModel.Apply(new MovementProfile(PickPower: 35), PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPath(g, m['S'], m['G'], pick, new PathOptions(true, false));
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps, s => s.Kind == MoveKind.Dig && g.Get(s.WorkTile!.Value).Thorns);
        var bare = JumpModel.Apply(new MovementProfile(), PlayerPhysics.Vanilla);
        Assert.False(Pathfinder.FindPath(g, m['S'], m['G'], bare, new PathOptions(true, false)).Success);
    }
}
