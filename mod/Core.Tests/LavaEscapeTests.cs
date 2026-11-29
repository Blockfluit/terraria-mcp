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
    public void ShallowLavaBesideALedge_WalkOutWithoutBuilding()
    {
        // A 3-deep lava pool (rows 12..14) beside a ledge whose top is row 12: the player at the pool's bottom wades to
        // the ledge and jumps up onto it (lava read as air, no building).
        var g = new GridBuilder(30, 17).Fill(0, 15, 29, 16, 'X').Fill(0, 12, 19, 14, 'L').Fill(20, 12, 29, 14, '#').Parse().Grid;
        var air = new GridBuilder(30, 17).Fill(0, 15, 29, 16, 'X').Fill(20, 12, 29, 14, '#').Parse().Grid;
        var start = new TilePoint(10, 14);
        var stands = LavaEscape.Stands(g, start);
        Assert.Contains(new TilePoint(22, 11), stands);
        var p = JumpModel.Apply(new MovementProfile(), PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPath(air, start, LavaEscape.Nearest(stands, start)!.Value, p,
            new PathOptions(AllowDig: false, AllowBuild: false, GoalSet: stands));
        Assert.True(r.Success, r.FailureReason);
        Assert.DoesNotContain(r.Steps, st => st.Kind == MoveKind.BuildPlatform);
    }
}
