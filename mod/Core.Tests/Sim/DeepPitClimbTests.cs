using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Engine test "climb out of a flooded pit": a non-swimmer at the bottom of a 4-wide, 13-deep shaft with 11 rows of
/// water (head under), no walls, rock all around. move_to to the rim: "unreachable: searched 318 nodes" (BuildUp
/// refused any climb with the head under water). The way out is a platform pillar placed during water jumps, anchored
/// to the shaft wall.
/// </summary>
public class DeepPitClimbTests(ITestOutputHelper output)
{
    private static MovementProfile Real(int builds = 60) =>
        JumpModel.Apply(new MovementProfile(PickPower: 35, BuildItemCount: builds), PlayerPhysics.Vanilla);

    /// <summary>Same layout as scripts/engine-test/scenarios/02-flooded-pit.json, shifted: surface row 10, shaft
    /// x=18..21 rows 10..22, water rows 12..22, floor row 23.</summary>
    internal static (ArrayTileGrid G, TilePoint S, TilePoint Goal) Pit(char rock = '#', int waterTop = 12)
    {
        var (g, _) = new GridBuilder(42, 30).Fill(0, 0, 41, 29, '.').Fill(0, 10, 40, 26, rock)
            .Fill(18, 10, 21, 22, '.').Fill(18, waterTop, 21, 22, '~').Parse();
        return (g, new TilePoint(19, 22), new TilePoint(32, 9));
    }

    private PathResult Find(ArrayTileGrid g, TilePoint s, TilePoint goal, MovementProfile p, PathOptions o)
    {
        var r = Pathfinder.FindPath(g, s, goal, p, o);
        output.WriteLine($"{r.Success} {r.FailureReason} " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{st.WorkTile}")));
        return r;
    }

    [Theory]
    [InlineData('#')]
    [InlineData('X')] // unbreakable for the pickaxe: no stair-digging out
    public void Planner_PillarsOutOfTheDeepPit(char rock)
    {
        var (g, s, goal) = Pit(rock);
        var r = Find(g, s, goal, Real(), new PathOptions());
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps, st => st.Kind == MoveKind.BuildPlatform);
    }

    [Fact]
    public void Planner_NoBuilding_Unreachable()
    {
        var (g, s, goal) = Pit('X');
        Assert.False(Find(g, s, goal, Real(), new PathOptions(AllowBuild: false)).Success);
    }

    [Theory]
    [InlineData('#', 12)]
    [InlineData('X', 12)]
    [InlineData('X', 14)]
    [InlineData('X', 17)]
    public void Sim_ClimbsOutOfTheDeepPit(char rock, int waterTop)
    {
        var (g, s, goal) = Pit(rock, waterTop);
        var sim = new MiniPhysics(g, s) { PickPower = 35, Platforms = 60 };
        var move = new MoveToSim(g, sim, goal, Real(), new PathOptions(), tolerance: 0, log: output.WriteLine);
        var outcome = move.Run(8000);
        if (outcome != MoveOutcome.Arrived)
            foreach (var l in move.Trace) output.WriteLine(l);
        output.WriteLine($"{outcome}: {move.Reason} after {sim.Ticks} ticks, {move.Replans} replans, placed {sim.Placed.Count}");
        Assert.Equal(MoveOutcome.Arrived, outcome);
        Assert.Null(sim.Hurt);
        Assert.Equal(0, sim.Misuse);
    }
}
