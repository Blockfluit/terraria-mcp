using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Instance 0 stalls among Corruption thorns (fixtures cave_5293_real, thorns_6074_real; real fair-vision crops).
/// 1: in an underground cave at (5293,627), over a floor of thorns, every move_to/explore failed "unreachable: searched 2
/// nodes" (the Magic Mirror was the only way out). 2: in a thorn forest move_to looped "path changed at Jump (6074,541)".
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class ThornStallTests(ITestOutputHelper output)
{
    private (MoveOutcome, MoveToSim, MiniPhysics) Walk(string fixture, TilePoint a, TilePoint b, bool cheap = true)
    {
        var g = MudBridgeTests.Fixture(fixture, cheap);
        var phys = PlayerPhysics.Vanilla with { Flight = MudBridgeTests.Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 210, BuildItemCount: 200, BuildPlatformCount: 0), phys);
        var sim = new MiniPhysics(g, a) { Platforms = 0, Blocks = 200, PickPower = 210, Flight = phys.Flight };
        var run = new MoveToSim(g, sim, b, profile, new PathOptions(), log: output.WriteLine) { LogTicks = Environment.GetEnvironmentVariable("LOGALL") != null };
        var o = run.Run(6000);
        output.WriteLine($"({a.X},{a.Y}) -> ({b.X},{b.Y}): {o} {run.Reason} ticks {sim.Ticks} replans {run.Replans} hurt {sim.Hurt}");
        foreach (var e in run.Events) output.WriteLine("  " + e);
        return (o, run, sim);
    }

    [Theory]
    [InlineData(5293, 627, 5285, 627)]
    [InlineData(5293, 627, 5280, 630)]
    [InlineData(5293, 627, 5300, 627)]
    public void CaveOverThorns_LeavesTheStart(int ax, int ay, int bx, int by)
    {
        var (o, _, _) = Walk("cave_5293_real", new TilePoint(ax, ay), new TilePoint(bx, by));
        Assert.Equal(MoveOutcome.Arrived, o);
    }

    [Theory]
    [InlineData(6062, 547, 6084, 545)]
    [InlineData(6074, 541, 6084, 545)]
    [InlineData(6084, 545, 6062, 547)]
    public void ThornForest_NoReplanLoop(int ax, int ay, int bx, int by)
    {
        var (o, run, _) = Walk("thorns_6074_real", new TilePoint(ax, ay), new TilePoint(bx, by));
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.True(run.Replans <= 1, $"replans {run.Replans}");
    }

    [Theory]
    [InlineData(17, 0, 0.5f, 100, true)] // pre-Hardmode start: 17 a hit, 5 hits < 100
    [InlineData(17, 0, 0.5f, 80, false)]
    [InlineData(17, 80, 1f, 6, true)] // endgame armour: 1 a hit
    [InlineData(10, 4, 0.5f, 40, false)]
    public void ThornsCheap_FiveHitsUnderLife(int raw, int def, float factor, int life, bool cheap) =>
        Assert.Equal(cheap, Gather.HotRisk.ThornsCheap(raw, def, factor, life));

    [Fact]
    public void CheapThorns_CostADetour()
    {
        // A thorn bush on flat ground with a 2-row hop over it: the walk goes over it, not through it.
        var (g, _) = ArrayTileGrid.Parse(new[]
        {
            "............",
            "............",
            "............",
            "............",
            "......t.....",
            "#####tt#####",
            "############",
        });
        var tiles = new TileInfo[g.Width, g.Height];
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++)
                tiles[x, y] = g.Get(x, y) is { Thorns: true } t ? t with { Kind = TileKind.Air } : g.Get(x, y);
        var cheap = new ArrayTileGrid(0, 0, tiles);
        var r = Pathfinder.FindPath(cheap, new TilePoint(0, 4), new TilePoint(10, 4), new MovementProfile(), new PathOptions());
        Assert.True(r.Success, r.FailureReason);
        Assert.DoesNotContain(r.Steps, s => s.Pos.X is >= 5 and <= 6 && s.Pos.Y >= 4);
    }
}
