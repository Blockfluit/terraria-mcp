using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Instance 0 (Fixtures/RealTerrain/crop_4184_real.txt, origin 4140,620): move_to from town to (3944,1320) failed
/// "path changed at Jump (4167,659) (repeatedly)", oscillating at (4184,648) (the west shore of a lake, above a platform shaft).
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class Crop4184Tests(ITestOutputHelper output)
{
    private (MoveOutcome, MoveToSim) Walk(TilePoint a, TilePoint b)
    {
        var g = MudBridgeTests.Fixture("crop_4184_real");
        var phys = PlayerPhysics.Vanilla with { Flight = MudBridgeTests.Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 210, BuildItemCount: 200, BuildPlatformCount: 0), phys);
        var sim = new MiniPhysics(g, a) { Platforms = 0, Blocks = 200, PickPower = 210, Flight = phys.Flight };
        var run = new MoveToSim(g, sim, b, profile, new PathOptions(), log: output.WriteLine) { LogTicks = Environment.GetEnvironmentVariable("LOGALL") != null };
        var o = run.Run(6000);
        output.WriteLine($"({a.X},{a.Y}) -> ({b.X},{b.Y}): {o} {run.Reason} ticks {sim.Ticks} replans {run.Replans} hurt {sim.Hurt}");
        foreach (var e in run.Events) output.WriteLine("  " + e);
        return (o, run);
    }

    [Theory]
    [InlineData(4176, 649, 4161, 671)]
    [InlineData(4184, 648, 4161, 671)]
    [InlineData(4205, 648, 4161, 671)]
    [InlineData(4176, 649, 4167, 659)]
    [InlineData(4205, 648, 4146, 664)]
    public void DownPastTheJump_NoReplanLoop(int ax, int ay, int bx, int by)
    {
        var (o, run) = Walk(new TilePoint(ax, ay), new TilePoint(bx, by));
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.DoesNotContain(run.Events, e => e.Contains("repeatedly"));
    }
}
