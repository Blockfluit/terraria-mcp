using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Instance 0 (jungle edge east of town, Fixtures/RealTerrain/mud_bridge_real.txt, origin 5830,565): move_to east over a
/// mud bridge (row 578, x5838-5872) with Jungle thorns on and above it failed "path changed at Jump (5861,577)
/// (repeatedly)" in 3 sessions (also at Jump (5879,589) and (5873,584)).
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class MudBridgeTests(ITestOutputHelper output)
{
    public const int OX = 5830, OY = 565;

    /// <summary>The real kit: Harpy Wings, Hermes Boots (as JungleFallJumpTests).</summary>
    private static readonly FlightStats Kit = new(130, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

    private static ArrayTileGrid Fixture()
    {
        var (g, _) = ArrayTileGrid.Parse(RealTerrainFuzzTests.Rows("mud_bridge_real"));
        var tiles = new TileInfo[g.Width, g.Height];
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++)
                tiles[x, y] = g.Get(x, y);
        return new ArrayTileGrid(OX, OY, tiles);
    }

    private (MoveOutcome, MoveToSim, MiniPhysics) Walk(TilePoint a, TilePoint b, bool vanilla = false)
    {
        var g = Fixture();
        var phys = vanilla ? PlayerPhysics.Vanilla : PlayerPhysics.Vanilla with { Flight = Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 210, BuildItemCount: 200, BuildPlatformCount: 0), phys);
        var sim = new MiniPhysics(g, a) { Platforms = 0, Blocks = 200, PickPower = 210, Flight = phys.Flight };
        var run = new MoveToSim(g, sim, b, profile, new PathOptions(), log: output.WriteLine) { LogTicks = Environment.GetEnvironmentVariable("LOGALL") != null };
        var o = run.Run(6000);
        output.WriteLine($"({a.X},{a.Y}) -> ({b.X},{b.Y}): {o} {run.Reason} ticks {sim.Ticks} replans {run.Replans} hurt {sim.Hurt}");
        foreach (var e in run.Events) output.WriteLine("  " + e);
        return (o, run, sim);
    }

    /// <summary>Cause: the planner (JumpModel's winged reach) flies a jump at a crossing level equal to its ceiling (here
    /// the thorns at y573 cap the head: feet no higher than y576, one row over the bridge), but the follower's FlyLevel
    /// wanted the level strictly under the ceiling, found none and hopped instead: a 1.7-tile hop from a standstill landed
    /// two tiles on, "path changed at Jump", replanned the same jump, repeatedly.</summary>
    [Theory]
    [InlineData(5833, 579, 5885, 589)] // from the ground west of the bridge, over it and down to the slab
    [InlineData(5845, 577, 5885, 589)] // was: 5 x "path changed at Jump (5875,596)", failed
    [InlineData(5861, 577, 5890, 589)]
    [InlineData(5873, 584, 5890, 589)]
    public void AcrossTheThornyBridge_FliesUnderTheThorns(int ax, int ay, int bx, int by)
    {
        var (o, run, _) = Walk(new TilePoint(ax, ay), new TilePoint(bx, by));
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.DoesNotContain(run.Events, e => e.StartsWith("path changed"));
    }
}
