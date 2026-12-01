using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Pillaring up in open air with blocks (user: "he can place the blocks more efficiently and get higher faster"): one
/// BuildPlatform step per row, each block anchored on the one below. A human holds jump and places a block under the
/// feet whenever the feet clear the next row, limited by the item's use time (10 ticks) and by placing reach (2 rows
/// under the feet): a short hop places two blocks. The follower used to place one block per jump, let go and land on it.
/// </summary>
public class PillarUpSimTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(20)]
    [InlineData(40)]
    public void MoveTo_PillarsUpOpenAir_SeveralRowsPerJump(int rows)
    {
        int floor = rows + 10;
        var b = new GridBuilder(160, floor + 3).Fill(0, floor, 159, floor + 2, '#').Fill(84, floor - rows, 90, floor - rows, '#');
        // (wide: the grid's edge reads as rock, and a pillar along it would anchor every third row)
        var (g, _) = b.Parse();
        var s = new TilePoint(80, floor - 1);
        var goal = new TilePoint(86, floor - rows - 1);
        var sim = new MiniPhysics(g, s) { Platforms = 0, Blocks = 200, PickPower = 0 };
        var profile = JumpModel.Apply(new MovementProfile(BuildItemCount: 200, BuildPlatformCount: 0), PlayerPhysics.Vanilla);
        var run = new MoveToSim(g, sim, goal, profile, new PathOptions(AllowDig: false), log: output.WriteLine);
        var outcome = run.Run(60 * 60);
        double rps = sim.Placed.Count * 60.0 / sim.Ticks; // pillar rows (one block each) per second, walk and plan included
        output.WriteLine($"{outcome}: {run.Reason}; {sim.Ticks} ticks, placed {sim.Placed.Count}, {rps:F2} rows/s, misuse {sim.Misuse}");
        Assert.Equal(MoveOutcome.Arrived, outcome);
        Assert.Equal(0, sim.Misuse);
        // Two blocks a hop (~12 ticks a row) plus the walk and plan; landing on every block was ~27 ticks a row.
        Assert.True(sim.Ticks < 15 * rows + 60, $"{sim.Ticks} ticks");
    }
}
