using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Tests;

public class LavaEscapeTests
{
    /// <summary>A bridge row 10 (x 0..20) over a lava sea (rows 20..29, floor 30); the player at the sea's bottom
    /// beyond the bridge's tip.</summary>
    private static ArrayTileGrid Sea() =>
        new GridBuilder(50, 32).Fill(0, 10, 20, 10, '#').Fill(0, 20, 49, 29, 'L').Fill(0, 30, 49, 31, 'X').Parse().Grid;

    [Fact]
    public void Stands_AreOnTheBridge_NeverInTheLava()
    {
        var g = Sea();
        var stands = LavaEscape.Stands(g, new TilePoint(25, 29));
        Assert.NotEmpty(stands);
        Assert.All(stands, s => Assert.True(s.Y == 9, $"stand {s}"));
        Assert.Contains(new TilePoint(20, 9), stands);
        var n = LavaEscape.Nearest(stands, new TilePoint(25, 29))!.Value;
        Assert.Equal(9, n.Y);
        Assert.True(n.X >= 15, $"nearest {n}"); // near the tip end
    }

    [Fact]
    public void WithTheLavaReadAsWater_TheWalkPillarsUpOntoTheBridge()
    {
        var g = Sea();
        // The lava-escape walk plans over the same grid with lava as water.
        var water = new GridBuilder(50, 32).Fill(0, 10, 20, 10, '#').Fill(0, 20, 49, 29, '~').Fill(0, 30, 49, 31, 'X').Parse().Grid;
        var start = new TilePoint(25, 29);
        var stands = LavaEscape.Stands(g, start);
        var p = JumpModel.Apply(new MovementProfile(BuildItemCount: 200, BuildPlatformCount: 0, MaxSubmergedSteps: BreathMath.MaxSteps), PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPath(water, start, LavaEscape.Nearest(stands, start)!.Value, p,
            new PathOptions(AllowDig: false, GoalSet: stands, MaxNodes: 200_000));
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(stands, s => s == r.Steps[^1].Pos);
    }
}
